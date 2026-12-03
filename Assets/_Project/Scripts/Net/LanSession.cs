using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

/// <summary>
/// 같은 네트워크(LAN)에서 호스트를 열고 접속한다. NetworkManager와 같은 오브젝트에 붙인다.
/// 호스트는 방을 만들 때 네 자리 방 코드(영문·숫자)를 만들고, 게임 포트와 함께 브로드캐스트로 알린다.
/// 접속하는 쪽은 코드를 입력해 <see cref="Join(string)"/>을 부르고, 그 코드의 알림만 듣고 붙는다.
/// 알림을 못 들으면 <see cref="m_FallbackAddress"/>로 붙는다 (에디터에서 둘을 띄울 때는 127.0.0.1). 이때도 호스트가 승인하면서 코드를 한 번 더 검사한다.
/// 정원(2명)이 차면 다음 접속은 거절한다. 세션 서비스(Relay·Lobby)는 쓰지 않는다.
/// 정원이 차면 호스트가 <see cref="StartGame"/>으로 게임을 시작하고, 모두에게 <see cref="GameStarted"/>를 알린다.
/// </summary>
[RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
public class LanSession : MonoBehaviour
{
    [SerializeField, Tooltip("게임 포트. 막혀 있으면 이 다음 번호들을 차례로 써 본다")] ushort m_Port = 7777;
    [SerializeField, Min(1), Tooltip("호스트를 열 때 시도할 포트 개수 (게임 포트부터 차례로)")] int m_PortTries = 10;
    [SerializeField, Tooltip("호스트 알림을 주고받는 UDP 포트")] ushort m_DiscoveryPort = 47777;
    [SerializeField, Min(0.1f), Tooltip("호스트 알림 간격(초)")] float m_AnnounceInterval = 1f;
    [SerializeField, Min(0f), Tooltip("호스트 알림을 기다리는 시간(초). 지나면 아래 주소로 붙는다")] float m_DiscoveryTimeout = 3f;
    [SerializeField, Tooltip("알림을 못 들었을 때 붙을 주소")] string m_FallbackAddress = "127.0.0.1";
    [SerializeField, Min(1), Tooltip("호스트 포함 최대 인원")] int m_MaxPlayers = 2;

    [Header("Debug")]
    [SerializeField, Tooltip("에디터·개발 빌드에서 화면 왼쪽 위에 호스트/접속 버튼을 띄운다 (Multiplayer Play Mode용)")] bool m_ShowDebugGui = true;

    const string k_StartGameMessage = "BombDefuse.StartGame";
    /// <summary>방 코드 길이.</summary>
    public const int RoomCodeLength = 4;
    // 헷갈리는 글자(0/O, 1/I)는 빼고 만든다. 입력은 모든 영문·숫자를 받는다
    const string k_RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    static LanSession s_Instance;

    NetworkManager m_NetworkManager;
    UnityTransport m_Transport;
    readonly LanDiscovery m_Discovery = new LanDiscovery();
    bool m_IsDiscovering;
    float m_DiscoveryEndTime;
    float m_NextAnnounceTime;
    // 실제로 연 포트 (기본 포트가 막혀 있으면 다음 번호)
    ushort m_ActivePort;
    // 호스트: 만든 코드. 클라이언트: 입력한 코드
    string m_RoomCode = "";

    public static LanSession Instance => s_Instance;

    /// <summary>지금 상태를 사람이 읽을 수 있게 적은 문구.</summary>
    public string Status { get; private set; } = "오프라인";

    public event Action<string> StatusChanged;

    /// <summary>지금 방의 코드. 호스트가 만들었거나 참가하려고 입력한 것. 방에 없으면 빈 문자열.</summary>
    public string RoomCode => m_RoomCode;

    /// <summary>호스트를 열었거나, 접속했거나, 접속하는 중.</summary>
    public bool IsActive => m_IsDiscovering || m_NetworkManager.IsListening;

    /// <summary>이번 접속에서 게임을 시작했는지. 나가거나 끊기면 다시 false.</summary>
    public bool IsGameStarted { get; private set; }

    /// <summary>호스트이고, 정원이 찼고, 아직 시작하지 않았다.</summary>
    public bool CanStartGame => m_NetworkManager.IsServer && !IsGameStarted && m_NetworkManager.ConnectedClientsIds.Count >= m_MaxPlayers;

    /// <summary>호스트가 게임을 시작했다. 호스트와 클라이언트 모두에서 한 번씩 불린다.</summary>
    public event Action GameStarted;

    /// <summary>게임 중에 상대가 나갔다 (호스트: 클라이언트가 나감, 클라이언트: 호스트가 끊김). 남은 쪽이 이긴다.</summary>
    public event Action OpponentLeft;

    void Awake()
    {
        s_Instance = this;
        m_NetworkManager = GetComponent<NetworkManager>();
        m_Transport = GetComponent<UnityTransport>();
        m_NetworkManager.NetworkConfig.ConnectionApproval = true;
    }

    void OnEnable()
    {
        m_NetworkManager.ConnectionApprovalCallback += ApproveConnection;
        m_NetworkManager.OnClientConnectedCallback += OnClientConnected;
        m_NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
        m_NetworkManager.OnTransportFailure += OnTransportFailure;
    }

    void OnDisable()
    {
        if (m_NetworkManager != null)
        {
            m_NetworkManager.ConnectionApprovalCallback -= ApproveConnection;
            m_NetworkManager.OnClientConnectedCallback -= OnClientConnected;
            m_NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
            m_NetworkManager.OnTransportFailure -= OnTransportFailure;
        }
        StopDiscovery();
    }

    void OnDestroy()
    {
        if (s_Instance == this)
            s_Instance = null;
        m_Discovery.Dispose();
    }

    public void StartHost()
    {
        if (IsActive)
            return;

        var address = LanDiscovery.GetLocalAddress();
        // 기본 포트가 막혀 있으면(이전 Play가 비정상으로 끝나 소켓이 남았거나 다른 프로그램이 쓰는 중) 다음 포트로 넘어간다.
        // 접속하는 쪽은 알림(UDP 47777)에서 실제 포트를 받으므로 어느 포트든 붙을 수 있다
        var opened = false;
        for (var i = 0; i < m_PortTries && !opened; i++)
        {
            m_ActivePort = (ushort)(m_Port + i);
            // 모든 어댑터에서 받는다. 표시용 주소는 LAN 주소
            m_Transport.SetConnectionData(address, m_ActivePort, "0.0.0.0");
            opened = m_NetworkManager.StartHost();
            if (!opened)
                Debug.LogWarning($"[LanSession] Port {m_ActivePort} is busy, trying the next one");
        }

        if (!opened)
        {
            SetStatus($"방을 만들지 못했습니다\n포트 {m_Port}-{m_Port + m_PortTries - 1}이 모두 사용 중");
            return;
        }

        m_RoomCode = NewRoomCode();
        m_Discovery.StartAnnouncing(m_DiscoveryPort);
        m_NextAnnounceTime = 0f;
        Debug.Log($"[LanSession] Hosting at {address}:{m_ActivePort} with room code {m_RoomCode}");
        SetStatus($"방 코드  {m_RoomCode}\n상대를 기다리는 중");
    }

    /// <summary>호스트가 알려 준 방 코드로 참가한다. 그 코드의 방만 찾아 붙는다.</summary>
    public void Join(string roomCode)
    {
        if (IsActive)
            return;

        var code = NormalizeRoomCode(roomCode);
        if (code.Length != RoomCodeLength)
        {
            SetStatus($"방 코드는 {RoomCodeLength}자리입니다");
            return;
        }

        m_RoomCode = code;
        try
        {
            m_Discovery.StartListening(m_DiscoveryPort);
        }
        catch (System.Net.Sockets.SocketException e)
        {
            Debug.LogWarning($"[LanSession] Can't listen for hosts: {e.Message}");
            Connect(m_FallbackAddress, m_Port);
            return;
        }

        m_IsDiscovering = true;
        m_DiscoveryEndTime = Time.unscaledTime + m_DiscoveryTimeout;
        SetStatus($"방 {m_RoomCode} 찾는 중...");
    }

    /// <summary>영문·숫자만 남기고 대문자로 바꾼다.</summary>
    public static string NormalizeRoomCode(string roomCode)
    {
        if (string.IsNullOrEmpty(roomCode))
            return "";

        var builder = new System.Text.StringBuilder(roomCode.Length);
        foreach (var c in roomCode)
            if (c < 128 && char.IsLetterOrDigit(c))
                builder.Append(char.ToUpperInvariant(c));
        return builder.ToString();
    }

    static string NewRoomCode()
    {
        var code = new char[RoomCodeLength];
        for (var i = 0; i < code.Length; i++)
            code[i] = k_RoomCodeAlphabet[UnityEngine.Random.Range(0, k_RoomCodeAlphabet.Length)];
        return new string(code);
    }

    public void Leave()
    {
        StopDiscovery();
        if (m_NetworkManager.IsListening)
            m_NetworkManager.Shutdown();
        IsGameStarted = false;
        m_RoomCode = "";
        SetStatus("오프라인");
    }

    /// <summary>
    /// 한 판이 끝나 로비(메인 메뉴)로 돌아왔을 때 부른다. 접속은 그대로 두고, 호스트가 다시 시작할 수 있게 한다.
    /// 호스트와 클라이언트 모두에서 부른다.
    /// </summary>
    public void ResetForNextGame()
    {
        if (!IsGameStarted)
            return;

        IsGameStarted = false;
        if (!m_NetworkManager.IsListening)
        {
            SetStatus("오프라인");
            return;
        }

        if (m_NetworkManager.IsServer)
            SetStatus(CanStartGame ? "다시 하려면 시작을 누르세요" : $"방 코드  {m_RoomCode}\n상대를 기다리는 중");
        else
            SetStatus("호스트가 다시 시작하기를 기다리는 중");
    }

    /// <summary>호스트만 쓴다. 클라이언트에게 시작을 알리고 자기도 시작한다.</summary>
    public void StartGame()
    {
        if (!CanStartGame)
            return;

        var clients = new List<ulong>(m_NetworkManager.ConnectedClientsIds);
        clients.Remove(NetworkManager.ServerClientId);
        using (var writer = new FastBufferWriter(0, Allocator.Temp))
            m_NetworkManager.CustomMessagingManager.SendNamedMessage(k_StartGameMessage, clients, writer);
        OnGameStarted();
    }

    void OnStartGameMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (senderClientId == NetworkManager.ServerClientId)
            OnGameStarted();
    }

    void OnGameStarted()
    {
        if (IsGameStarted)
            return;

        IsGameStarted = true;
        SetStatus("게임 중");
        GameStarted?.Invoke();
    }

    void Update()
    {
        if (m_IsDiscovering)
        {
            if (m_Discovery.TryReceive(m_RoomCode, out var address, out var port))
            {
                StopDiscovery();
                Connect(address, port);
            }
            else if (Time.unscaledTime >= m_DiscoveryEndTime)
            {
                StopDiscovery();
                Connect(m_FallbackAddress, m_Port);
            }
        }
        else if (m_NetworkManager.IsServer && Time.unscaledTime >= m_NextAnnounceTime)
        {
            m_NextAnnounceTime = Time.unscaledTime + m_AnnounceInterval;
            m_Discovery.Broadcast(m_ActivePort, m_RoomCode);
        }
    }

    void Connect(string address, ushort port)
    {
        m_Transport.SetConnectionData(address, port);
        // 호스트가 승인할 때 검사할 방 코드
        m_NetworkManager.NetworkConfig.ConnectionData = System.Text.Encoding.UTF8.GetBytes(m_RoomCode);
        if (m_NetworkManager.StartClient())
        {
            // 메시지 관리자는 접속할 때마다 새로 만들어지므로 매번 등록한다
            m_NetworkManager.CustomMessagingManager.RegisterNamedMessageHandler(k_StartGameMessage, OnStartGameMessage);
            SetStatus($"접속하는 중 ({address}:{port})...");
        }
        else
        {
            SetStatus($"접속하지 못했습니다 ({address}:{port})");
        }
    }

    void StopDiscovery()
    {
        m_IsDiscovering = false;
        m_Discovery.Dispose();
    }

    void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        // 호스트 자신은 ConnectedClientsIds에 아직 없을 때 승인된다. 자기 코드는 검사하지 않는다
        var isHost = request.ClientNetworkId == NetworkManager.ServerClientId;
        var isFull = m_NetworkManager.ConnectedClientsIds.Count >= m_MaxPlayers;
        var sentCode = request.Payload != null ? System.Text.Encoding.UTF8.GetString(request.Payload) : "";
        var wrongCode = !isHost && !string.Equals(sentCode, m_RoomCode, StringComparison.OrdinalIgnoreCase);

        var approved = !isFull && !wrongCode;
        response.Approved = approved;
        response.CreatePlayerObject = approved;
        response.Reason = isFull ? "방이 가득 찼습니다" : wrongCode ? "방 코드가 다릅니다" : null;
    }

    void OnClientConnected(ulong clientId)
    {
        if (m_NetworkManager.IsServer)
        {
            var count = m_NetworkManager.ConnectedClientsIds.Count;
            if (count >= m_MaxPlayers)
            {
                // 정원이 찼으니 더 알리지 않는다
                m_Discovery.Dispose();
                SetStatus($"방 코드  {m_RoomCode}\n플레이어 {count}/{m_MaxPlayers}\n시작을 누르세요");
            }
        }
        else if (clientId == m_NetworkManager.LocalClientId)
        {
            SetStatus("접속했습니다\n호스트가 시작하기를 기다리는 중");
        }
    }

    void OnClientDisconnected(ulong clientId)
    {
        if (m_NetworkManager.IsServer)
        {
            if (clientId == NetworkManager.ServerClientId || m_NetworkManager.ShutdownInProgress)
                return;

            // 자리가 났으니 다시 알린다
            m_Discovery.StartAnnouncing(m_DiscoveryPort);
            if (IsGameStarted)
                OpponentLeft?.Invoke();
            IsGameStarted = false;
            SetStatus($"상대가 나갔습니다\n방 코드  {m_RoomCode}\n상대를 기다리는 중");
            return;
        }

        // 클라이언트: 호스트가 끊었거나, 정원이 찼거나, 접속에 실패했다
        if (IsGameStarted)
            OpponentLeft?.Invoke();
        IsGameStarted = false;
        var reason = m_NetworkManager.DisconnectReason;
        SetStatus(string.IsNullOrEmpty(reason) ? "연결이 끊겼습니다" : $"연결이 끊겼습니다: {reason}");
    }

    void OnTransportFailure()
    {
        StopDiscovery();
        SetStatus("네트워크 오류");
    }

    void SetStatus(string status)
    {
        if (Status == status)
            return;

        Status = status;
        Debug.Log($"[LanSession] {status.Replace('\n', ' ')}");
        StatusChanged?.Invoke(status);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    string m_DebugCode = "";

    void OnGUI()
    {
        if (!m_ShowDebugGui)
            return;

        GUILayout.BeginArea(new Rect(10, 10, 260, 210), GUI.skin.box);
        GUILayout.Label(Status);
        GUI.enabled = !IsActive;
        if (GUILayout.Button("Host"))
            StartHost();
        GUILayout.BeginHorizontal();
        m_DebugCode = GUILayout.TextField(m_DebugCode, RoomCodeLength, GUILayout.Width(80));
        if (GUILayout.Button("Join"))
            Join(m_DebugCode);
        GUILayout.EndHorizontal();
        GUI.enabled = CanStartGame;
        if (GUILayout.Button("Start Game"))
            StartGame();
        GUI.enabled = IsActive;
        if (GUILayout.Button("Leave"))
            Leave();
        GUI.enabled = true;
        GUILayout.EndArea();
    }
#endif
}
