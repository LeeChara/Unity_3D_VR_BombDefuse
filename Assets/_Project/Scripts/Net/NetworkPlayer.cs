using System.Collections.Generic;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

/// <summary>
/// 접속한 플레이어 한 명. NetworkManager의 Player Prefab이다.
/// 주인(그 플레이어 본인)은 자기 XR Origin의 머리·양손 위치를 Head/LeftHand/RightHand에 복사하고,
/// 자식의 NetworkTransform(주인 권한)이 그 위치를 다른 쪽에 보낸다. 주인 화면에서는 자기 아바타를 숨긴다.
/// 좌석은 호스트가 접속 순서대로 비어 있는 번호를 준다. 주인은 배정된 의자 뒤로 옮겨지고 그 의자에만 앉을 수 있다.
/// </summary>
public class NetworkPlayer : NetworkBehaviour
{
    [SerializeField] Transform m_Head;
    [SerializeField] Transform m_LeftHand;
    [SerializeField] Transform m_RightHand;

    static readonly List<NetworkPlayer> s_Players = new List<NetworkPlayer>();

    // 좌석 번호 (0 = 좌석 1). 호스트만 정한다. -1이면 아직 없음
    readonly NetworkVariable<int> m_SeatIndex = new NetworkVariable<int>(-1);

    XROrigin m_Origin;
    SeatedPlayer m_SeatedPlayer;
    XRInputModalityManager m_InputModality;

    /// <summary>이 기기의 플레이어. 접속 전에는 null.</summary>
    public static NetworkPlayer Local { get; private set; }

    public static IReadOnlyList<NetworkPlayer> Players => s_Players;

    public int SeatIndex => m_SeatIndex.Value;

    /// <summary>좌석 번호 (1부터). 아직 없으면 0.</summary>
    public int SeatNumber => m_SeatIndex.Value + 1;

    /// <summary>아바타 머리. 머리 위에 무언가 붙일 때 쓴다.</summary>
    public Transform Head => m_Head;

    /// <summary>이 기기의 플레이어 좌석 번호 (1부터). 접속 전이면 0.</summary>
    public static int LocalSeatNumber => Local != null ? Local.SeatNumber : 0;

    /// <summary>그 좌석의 플레이어. 없으면 null.</summary>
    public static NetworkPlayer AtSeat(int seatNumber)
    {
        foreach (var player in s_Players)
        {
            if (player.SeatNumber == seatNumber)
                return player;
        }

        return null;
    }

    /// <summary>
    /// 그 좌석의 맞을 수 있는 몸. 이 기기의 플레이어면 XR Origin의 <see cref="PlayerBody"/>, 상대면 아바타의 <see cref="AvatarBody"/>.
    /// </summary>
    public static Damageable BodyAtSeat(int seatNumber)
    {
        if (seatNumber < 1)
            return null;
        if (seatNumber == LocalSeatNumber)
        {
            var body = FindAnyObjectByType<PlayerBody>();
            return body != null ? body.GetComponent<Damageable>() : null;
        }

        var player = AtSeat(seatNumber);
        return player != null ? player.GetComponent<Damageable>() : null;
    }

    public override void OnNetworkSpawn()
    {
        s_Players.Add(this);

        if (IsServer)
            m_SeatIndex.Value = FindFreeSeatIndex();

        if (IsOwner)
            SetUpLocal();
    }

    public override void OnNetworkDespawn()
    {
        s_Players.Remove(this);

        if (IsOwner)
        {
            m_SeatIndex.OnValueChanged -= OnSeatIndexChanged;
            if (m_SeatedPlayer != null)
                m_SeatedPlayer.AssignedSeat = null;
            if (Local == this)
                Local = null;
        }
    }

    void SetUpLocal()
    {
        Local = this;

        // 자기 머리와 손은 XR 리그가 그리고, 자기 몸은 XR 리그의 PlayerBody가 맞는다
        foreach (var avatarRenderer in GetComponentsInChildren<Renderer>(true))
            avatarRenderer.enabled = false;
        if (TryGetComponent<AvatarBody>(out var avatarBody))
            avatarBody.SetHitboxesEnabled(false);

        m_Origin = FindAnyObjectByType<XROrigin>();
        if (m_Origin == null)
        {
            Debug.LogError("[NetworkPlayer] No XR Origin in the scene", this);
            return;
        }

        m_SeatedPlayer = m_Origin.GetComponent<SeatedPlayer>();
        m_InputModality = m_Origin.GetComponentInChildren<XRInputModalityManager>(true);

        m_SeatIndex.OnValueChanged += OnSeatIndexChanged;
        ApplySeat(m_SeatIndex.Value);
    }

    void OnSeatIndexChanged(int previous, int current) => ApplySeat(current);

    void ApplySeat(int index)
    {
        if (index < 0 || m_SeatedPlayer == null)
            return;

        var seat = SeatRegistry.Instance != null ? SeatRegistry.Instance.GetSeat(index) : null;
        if (seat == null)
        {
            Debug.LogError($"[NetworkPlayer] No seat {index + 1} in SeatRegistry", this);
            return;
        }

        m_SeatedPlayer.AssignedSeat = seat;
        m_SeatedPlayer.PlaceBehind(seat);
    }

    int FindFreeSeatIndex()
    {
        var count = SeatRegistry.Instance != null ? SeatRegistry.Instance.Count : 0;
        for (var index = 0; index < count; index++)
        {
            var taken = false;
            foreach (var player in s_Players)
            {
                if (player != this && player.m_SeatIndex.Value == index)
                    taken = true;
            }

            if (!taken)
                return index;
        }

        Debug.LogError("[NetworkPlayer] No free seat", this);
        return -1;
    }

    void LateUpdate()
    {
        if (!IsSpawned || !IsOwner || m_Origin == null)
            return;

        // 죽으면 아바타가 맞은 충격에 휘청이다가 잠시 뒤 털썩 쓰러져 멈춘다 (상대 화면에서 더 움직이지 않는다)
        if (m_LocalBody == null)
            m_LocalBody = m_Origin.GetComponent<PlayerBody>();
        var damageable = m_LocalBody != null ? m_LocalBody.Damageable : null;
        if (damageable != null && damageable.IsDead)
        {
            if (!m_Dying)
                BeginDeath();
            UpdateDeath();
            return;
        }
        m_Dying = false;

        Copy(m_Origin.Camera.transform, m_Head);
        // 못 쓰는 팔은 손이 몸 옆으로 늘어진다
        if (m_LocalBody != null && m_LocalBody.IsArmOff(0))
            Hang(m_LeftHand, -1f);
        else
            Copy(GetHandSource(true), m_LeftHand);
        if (m_LocalBody != null && m_LocalBody.IsArmOff(1))
            Hang(m_RightHand, 1f);
        else
            Copy(GetHandSource(false), m_RightHand);
    }

    [Header("사망 연출")]
    [SerializeField, Min(0.01f), Tooltip("맞는 순간 머리가 뒤로 젖혀지는 시간(초)")] float m_HitJoltTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("맞고 휘청이다가 쓰러지기 시작할 때까지(초)")] float m_CollapseDelay = 2f;
    [SerializeField, Min(0.01f), Tooltip("털썩 쓰러지는 시간(초)")] float m_CollapseTime = 0.35f;

    PlayerBody m_LocalBody;
    bool m_Dying;
    bool m_Collapsed;
    float m_DeathTime;
    // 죽은 순간 자세와 앞 방향
    Vector3 m_DeathHeadPosition;
    Quaternion m_DeathHeadRotation;
    Vector3 m_DeathForward;
    Vector3 m_DeathLeft;
    Vector3 m_DeathRight;

    void BeginDeath()
    {
        m_Dying = true;
        m_Collapsed = false;
        m_DeathTime = Time.time;
        m_DeathHeadPosition = m_Head.position;
        m_DeathHeadRotation = m_Head.rotation;
        m_DeathForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
        if (m_DeathForward.sqrMagnitude < 0.0001f)
            m_DeathForward = Vector3.forward;
        m_DeathForward.Normalize();
        m_DeathLeft = m_LeftHand != null ? m_LeftHand.position : m_Head.position;
        m_DeathRight = m_RightHand != null ? m_RightHand.position : m_Head.position;
    }

    // 1) 맞은 충격에 머리가 뒤로 젖혀지고 손이 벌어진다
    // 2) 휘청이며 버티는 사이 손이 처지기 시작한다
    // 3) 털썩: 가속하며 앞으로 고꾸라지고, 닿는 순간 소리를 낸다 (player_collapsed)
    void UpdateDeath()
    {
        var elapsed = Time.time - m_DeathTime;
        var up = Vector3.up;
        var forward = m_DeathForward;

        // 젖혀진 자세: 머리가 뒤로 8cm, 위로 20도
        var jolt = 1f - Mathf.Pow(1f - Mathf.Clamp01(elapsed / m_HitJoltTime), 3f);
        var staggerTime = Mathf.Max(0f, elapsed - m_HitJoltTime);
        var sway = Mathf.Sin(staggerTime * 3.1f) * 0.025f * Mathf.Clamp01(staggerTime * 2f);
        var right = Vector3.Cross(up, forward);
        var joltPosition = m_DeathHeadPosition - forward * 0.08f + up * 0.02f + right * sway;
        var joltRotation = Quaternion.AngleAxis(-20f, right) * m_DeathHeadRotation * Quaternion.Euler(0f, 0f, sway * 120f);

        // 쓰러진 자세: 고개를 앞으로 떨구고 몸이 내려앉는다
        var slumpPosition = m_DeathHeadPosition + Vector3.down * 0.42f + forward * 0.2f;
        var slumpRotation = Quaternion.LookRotation(Vector3.Slerp(forward, Vector3.down, 0.8f), forward);

        var fall = Mathf.Clamp01((elapsed - m_CollapseDelay) / m_CollapseTime);
        // 떨어질수록 빨라진다 (털썩)
        var fallEased = fall * fall;
        var headPosition = Vector3.Lerp(Vector3.Lerp(m_DeathHeadPosition, joltPosition, jolt), slumpPosition, fallEased);
        var headRotation = Quaternion.Slerp(Quaternion.Slerp(m_DeathHeadRotation, joltRotation, jolt), slumpRotation, fallEased);
        m_Head.SetPositionAndRotation(headPosition, headRotation);

        // 손: 충격에 바깥으로 벌어졌다가, 버티는 동안 처지고, 쓰러지면 늘어진다
        var droop = Mathf.Clamp01(staggerTime / Mathf.Max(0.01f, m_CollapseDelay)) * 0.5f;
        var handWeight = Mathf.Max(droop, fallEased);
        MoveDyingHand(m_LeftHand, m_DeathLeft, -1f, jolt, handWeight);
        MoveDyingHand(m_RightHand, m_DeathRight, 1f, jolt, handWeight);

        if (fall >= 1f && !m_Collapsed)
        {
            m_Collapsed = true;
            GameEvents.Raise(new GameEvent("player_collapsed", SeatNumber).WithPosition(slumpPosition));
        }
    }

    void MoveDyingHand(Transform hand, Vector3 start, float side, float jolt, float hangWeight)
    {
        if (hand == null)
            return;

        var right = Vector3.Cross(Vector3.up, m_DeathForward);
        var flung = start + right * (side * 0.08f * jolt) - m_DeathForward * (0.05f * jolt);
        // 죽은 순간 머리 기준으로 몸 옆에 늘어뜨린다 (쓰러지며 내려간 머리를 따라가면 바닥까지 내려간다)
        var hangPosition = m_DeathHeadPosition + Vector3.down * 0.75f + right * (side * 0.22f) + m_DeathForward * 0.15f;
        var hangRotation = Quaternion.LookRotation(Vector3.down, m_DeathForward);
        hand.SetPositionAndRotation(Vector3.Lerp(flung, hangPosition, hangWeight), Quaternion.Slerp(hand.rotation, hangRotation, hangWeight));
    }

    // 손을 어깨 아래(side: -1 왼쪽, 1 오른쪽)로 옮긴다
    void Hang(Transform hand, float side)
    {
        if (hand == null)
            return;

        HangPose(side, out var position, out var rotation);
        hand.SetPositionAndRotation(position, rotation);
    }

    void HangPose(float side, out Vector3 position, out Quaternion rotation)
    {
        var forward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();
        var right = Vector3.Cross(Vector3.up, forward);
        position = m_Head.position + Vector3.down * 0.8f + right * (side * 0.22f) + forward * 0.12f;
        rotation = Quaternion.LookRotation(Vector3.down, forward);
    }

    // 손 추적 중이면 손, 아니면 컨트롤러
    Transform GetHandSource(bool left)
    {
        if (m_InputModality == null)
            return null;

        var hand = left ? m_InputModality.leftHand : m_InputModality.rightHand;
        var controller = left ? m_InputModality.leftController : m_InputModality.rightController;
        if (hand != null && hand.activeInHierarchy)
            return hand.transform;
        return controller != null ? controller.transform : null;
    }

    static void Copy(Transform source, Transform target)
    {
        if (source != null && target != null)
            target.SetPositionAndRotation(source.position, source.rotation);
    }
}
