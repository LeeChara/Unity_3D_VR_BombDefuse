using UnityEngine;

/// <summary>
/// 진행자 코드 애니메이션 (Animator 없이 뼈를 직접 돌린다). 진행자 오브젝트에 붙인다.
/// 진행자는 점잖아 보여야 하므로 움직임은 작고 느리게 한다.
/// - 바라보기: 이벤트의 주인공(정답자, 오답자, 사수, 맞은 사람, 사망자, 승자)을 잠깐 천천히 본다. 평소에는 정면을 본다.
///   가슴·목이 나눠서 돌아간다.
/// - 숨쉬기: 가슴과 어깨가 아주 조금 오르내린다.
/// - 말하기: 진행자 목소리 소리 크기에 맞춰 고개가 살짝 움직인다.
/// - 동작 (작게, 한 번씩): 정답·승리는 끄덕임, 시간 초과는 고개 젓기, 총 지급은 몸을 조금 숙이기, 자신 명중·빈 약실은 고개를 살짝 기울이기,
///   공포 단계 상승은 고개를 들었다 내리기.
/// 이벤트는 네트워크로 전달되므로 모든 기기에서 같이 움직인다.
/// 뼈는 이름으로 찾는다 (Tripo 리깅: Spine, Chest, UpperChest, Neck, Head, Left_Shoulder, Right_Shoulder). 매 프레임 처음 자세에서 다시 계산한다.
/// </summary>
public class HostAnimator : MonoBehaviour
{
    [SerializeField] GameFlowController m_Flow;
    [SerializeField, Tooltip("진행자 목소리 (말할 때 고개). 비우면 이 오브젝트의 AudioSource")] AudioSource m_Voice;

    [Header("뼈 (비우면 이름으로 찾는다)")]
    [SerializeField] Transform m_Spine;
    [SerializeField] Transform m_Chest;
    [SerializeField] Transform m_Neck;
    [SerializeField] Transform m_Head;
    [SerializeField] Transform m_LeftShoulder;
    [SerializeField] Transform m_RightShoulder;

    [Header("바라보기")]
    [SerializeField, Range(0f, 120f), Tooltip("좌우로 돌릴 수 있는 최대 각도(도)")] float m_MaxYaw = 80f;
    [SerializeField, Range(0f, 60f), Tooltip("위아래로 돌릴 수 있는 최대 각도(도)")] float m_MaxPitch = 30f;
    [SerializeField, Min(0.1f), Tooltip("고개가 따라가는 빠르기 (클수록 빠름)")] float m_LookSpeed = 1.5f;
    [SerializeField, Tooltip("이벤트 주인공을 바라보는 시간(초)")] float m_EventLookTime = 3f;

    [Header("숨쉬기")]
    [SerializeField, Min(0.5f), Tooltip("한 번 숨 쉬는 시간(초)")] float m_BreathPeriod = 5f;
    [SerializeField, Range(0f, 5f), Tooltip("가슴이 들리는 각도(도)")] float m_BreathAngle = 0.8f;
    [SerializeField, Range(0f, 5f), Tooltip("어깨가 들리는 각도(도)")] float m_ShoulderAngle = 0.5f;
    [SerializeField, Range(0f, 3f), Tooltip("몸이 좌우로 흔들리는 각도(도)")] float m_SwayAngle = 0.3f;

    [Header("말하기")]
    [SerializeField, Range(0f, 15f), Tooltip("말할 때 고개가 움직이는 최대 각도(도)")] float m_TalkNodAngle = 2f;
    [SerializeField, Min(0.1f), Tooltip("소리 크기를 각도로 바꾸는 배율")] float m_TalkGain = 12f;

    // 가슴·목이 바라보기 각도를 나눠 가진다 (합 1). 머리 뼈는 목을 그대로 따라간다:
    // 이 모델(Tripo 자동 리깅)은 가면이 목·머리 뼈에 나눠 붙어 있어서, 머리 뼈만 돌리면 가면이 덜 돌아가고 일그러진다
    const float k_ChestShare = 0.2f;

    enum Gesture { None, Nod, Shake, Lean, Mock, LookUp }

    Quaternion m_SpineRest, m_ChestRest, m_NeckRest, m_HeadRest, m_LeftShoulderRest, m_RightShoulderRest;
    float m_Yaw, m_Pitch;
    int m_FocusSeat;
    float m_FocusUntil;
    Gesture m_Gesture;
    float m_GestureStart;
    float m_GestureLength;
    float m_Talk;
    readonly float[] m_Samples = new float[256];
    bool m_Ready;

    void Start()
    {
        m_Spine = m_Spine != null ? m_Spine : FindBone("Spine");
        m_Chest = m_Chest != null ? m_Chest : FindBone("UpperChest") ?? FindBone("Chest");
        m_Neck = m_Neck != null ? m_Neck : FindBone("Neck");
        m_Head = m_Head != null ? m_Head : FindBone("Head");
        m_LeftShoulder = m_LeftShoulder != null ? m_LeftShoulder : FindBone("Left_Shoulder");
        m_RightShoulder = m_RightShoulder != null ? m_RightShoulder : FindBone("Right_Shoulder");
        if (m_Voice == null)
            m_Voice = GetComponent<AudioSource>();

        if (m_Head == null || m_Neck == null)
        {
            Debug.LogWarning("[HostAnimator] 머리·목 뼈를 찾지 못해 끈다", this);
            enabled = false;
            return;
        }

        m_SpineRest = Rest(m_Spine);
        m_ChestRest = Rest(m_Chest);
        m_NeckRest = Rest(m_Neck);
        m_HeadRest = Rest(m_Head);
        m_LeftShoulderRest = Rest(m_LeftShoulder);
        m_RightShoulderRest = Rest(m_RightShoulder);
        m_Ready = true;

        if (m_Flow != null)
            m_Flow.StateMachine.StateChanged += OnStateChanged;
        GameEvents.Raised += OnEvent;
    }

    void OnDestroy()
    {
        if (m_Flow != null)
            m_Flow.StateMachine.StateChanged -= OnStateChanged;
        GameEvents.Raised -= OnEvent;
    }

    static Quaternion Rest(Transform bone) => bone != null ? bone.localRotation : Quaternion.identity;

    Transform FindBone(string boneName)
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
            if (t.name == boneName)
                return t;
        return null;
    }

    // ── 이벤트 ──

    void OnEvent(GameEvent e)
    {
        switch (e.Name)
        {
            case "player_seated":
                Focus(e.Player, 2f);
                break;
            case "answer_wrong":
                Focus(e.Player, 1.5f);
                break;
            case "answer_correct":
                Focus(e.Player, m_EventLookTime);
                Play(Gesture.Nod, 1.4f);
                break;
            case "quiz_timeout":
                Play(Gesture.Shake, 2f);
                break;
            case "dread_changed":
                Play(Gesture.LookUp, 3f);
                break;
            case "gun_handover":
                Focus(e.Player, 4f);
                Play(Gesture.Lean, 2.5f);
                break;
            case "hammer_cock":
                Focus(e.Player, 2f);
                break;
            case "shot_hit_opponent":
            case "shot_blank_opponent":
                Focus(e.Target, m_EventLookTime);
                break;
            case "shot_hit_self":
            case "shot_blank_self":
                Focus(e.Player, m_EventLookTime);
                Play(Gesture.Mock, 2f);
                break;
            case "shot_miss":
                Focus(e.Player, 2f);
                break;
            case "player_died":
                Focus(e.Player, 4f);
                break;
            case "player_won":
                Focus(e.Player, 6f);
                Play(Gesture.Nod, 1.4f);
                break;
        }
    }

    void OnStateChanged(GameState previous, GameState next)
    {
        if (next == GameState.Lobby || next == GameState.Seating)
        {
            m_FocusSeat = 0;
            m_Gesture = Gesture.None;
        }
    }

    void Focus(int seat, float seconds)
    {
        if (seat <= 0)
            return;
        m_FocusSeat = seat;
        m_FocusUntil = Time.time + seconds;
    }

    void Play(Gesture gesture, float seconds)
    {
        m_Gesture = gesture;
        m_GestureStart = Time.time;
        m_GestureLength = seconds;
    }

    // ── 매 프레임 ──

    void LateUpdate()
    {
        if (!m_Ready)
            return;

        // 처음 자세로 돌려 놓고 그 위에 더한다 (Animator가 없어서 그대로 두면 계속 쌓인다)
        SetLocal(m_Spine, m_SpineRest);
        SetLocal(m_Chest, m_ChestRest);
        SetLocal(m_Neck, m_NeckRest);
        SetLocal(m_Head, m_HeadRest);
        SetLocal(m_LeftShoulder, m_LeftShoulderRest);
        SetLocal(m_RightShoulder, m_RightShoulderRest);

        var up = transform.up;
        var right = transform.right;
        var time = Time.time;

        // 숨쉬기와 흔들림
        var breath = Mathf.Sin(time * Mathf.PI * 2f / m_BreathPeriod);
        var sway = Mathf.Sin(time * Mathf.PI * 2f / (m_BreathPeriod * 2.3f) + 1.3f);
        Rotate(m_Spine, up, sway * m_SwayAngle);
        Rotate(m_Chest, right, -breath * m_BreathAngle);
        Rotate(m_LeftShoulder, transform.forward, breath * m_ShoulderAngle);
        Rotate(m_RightShoulder, transform.forward, -breath * m_ShoulderAngle);

        // 동작 (머리·상체)
        var gesture = GestureOffset(time, out var chestPitch);
        Rotate(m_Chest, right, chestPitch);

        // 바라보기: 이벤트 주인공 쪽, 없으면 정면으로 천천히 돌아간다
        var yaw = 0f;
        var pitch = 0f;
        if (TryGetLookTarget(out var target))
        {
            var local = transform.InverseTransformDirection(target - m_Head.position);
            yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -m_MaxYaw, m_MaxYaw);
            pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -m_MaxPitch, m_MaxPitch);
        }
        var t = 1f - Mathf.Exp(-m_LookSpeed * Time.deltaTime);
        m_Yaw = Mathf.Lerp(m_Yaw, yaw, t);
        m_Pitch = Mathf.Lerp(m_Pitch, pitch, t);

        // 말하기: 목소리 크기만큼 고개를 숙였다 든다
        var talkTarget = 0f;
        if (m_Voice != null && m_Voice.isPlaying)
        {
            m_Voice.GetOutputData(m_Samples, 0);
            var sum = 0f;
            foreach (var s in m_Samples)
                sum += s * s;
            talkTarget = Mathf.Clamp01(Mathf.Sqrt(sum / m_Samples.Length) * m_TalkGain);
        }
        m_Talk = Mathf.Lerp(m_Talk, talkTarget, 1f - Mathf.Exp(-14f * Time.deltaTime));

        var headYaw = m_Yaw + gesture.x;
        var headPitch = m_Pitch + gesture.y + m_Talk * m_TalkNodAngle;
        var headRoll = gesture.z;

        // 바라볼 방향 전체를 회전 하나로 만들고 가슴 → 목 → 머리가 몫만큼 나눠 가진다.
        // 같은 회전을 나누면 자식이 부모 몫을 이어받아 머리는 정확히 전체만큼 돌아간다
        var bodyLook = LookRotation(m_Yaw, m_Pitch, 0f);
        var headLook = LookRotation(headYaw, headPitch, headRoll);
        Share(m_Chest, bodyLook, k_ChestShare);
        // 목은 가슴이 돈 만큼을 빼고 나머지를 돌려, 목 끝(머리·가면)이 정확히 전체만큼 돌아가게 한다
        Share(m_Neck, headLook * Quaternion.Inverse(Quaternion.Slerp(Quaternion.identity, bodyLook, k_ChestShare)), 1f);
    }

    // 몸 기준으로 기울이고(앞축) → 숙이고(옆축) → 돌린다(위축)
    Quaternion LookRotation(float yaw, float pitch, float roll) =>
        Quaternion.AngleAxis(yaw, transform.up) * Quaternion.AngleAxis(pitch, transform.right) * Quaternion.AngleAxis(roll, transform.forward);

    static void Share(Transform bone, Quaternion look, float share)
    {
        if (bone != null)
            bone.rotation = Quaternion.Slerp(Quaternion.identity, look, share) * bone.rotation;
    }

    // 동작마다 머리 (좌우, 위아래, 기울기) 각도와 가슴 숙임 각도. 시작과 끝은 부드럽게
    Vector3 GestureOffset(float time, out float chestPitch)
    {
        chestPitch = 0f;
        if (m_Gesture == Gesture.None)
            return Vector3.zero;

        var t = (time - m_GestureStart) / m_GestureLength;
        if (t >= 1f)
        {
            m_Gesture = Gesture.None;
            return Vector3.zero;
        }

        var envelope = Mathf.Sin(t * Mathf.PI);
        switch (m_Gesture)
        {
            case Gesture.Nod:
                // 천천히 한 번 끄덕인다
                return new Vector3(0f, 4f * envelope, 0f);
            case Gesture.Shake:
                // 천천히 한 번 좌우로 젓는다
                return new Vector3(Mathf.Sin(t * Mathf.PI * 2f) * 5f * envelope, 0f, 0f);
            case Gesture.Lean:
                chestPitch = 4f * envelope;
                return new Vector3(0f, 2f * envelope, 0f);
            case Gesture.Mock:
                // 고개를 살짝 기울인다
                return new Vector3(0f, 0f, 6f * envelope);
            case Gesture.LookUp:
                return new Vector3(0f, -8f * envelope, 0f);
        }

        return Vector3.zero;
    }

    bool TryGetLookTarget(out Vector3 target)
    {
        // 이벤트 주인공을 보는 동안만 목표가 있다. 평소에는 정면
        target = default;
        return m_FocusSeat > 0 && Time.time < m_FocusUntil && TryGetHead(m_FocusSeat, out target);
    }

    bool TryGetHead(int seat, out Vector3 position)
    {
        position = default;
        if (m_Flow == null || seat <= 0)
            return false;
        var head = m_Flow.HeadOf(seat);
        if (head == null || !head.gameObject.activeInHierarchy)
            return false;
        position = head.position;
        return true;
    }

    static void SetLocal(Transform bone, Quaternion rotation)
    {
        if (bone != null)
            bone.localRotation = rotation;
    }

    static void Rotate(Transform bone, Vector3 axis, float angle)
    {
        if (bone != null && angle != 0f)
            bone.rotation = Quaternion.AngleAxis(angle, axis) * bone.rotation;
    }
}
