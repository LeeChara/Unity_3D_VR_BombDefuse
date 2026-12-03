using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

/// <summary>
/// 상대 플레이어 아바타의 전신 모델. NetworkPlayer에 붙인다. 좌석마다 다른 모델(좌석 1 = Player1, 좌석 2 = Player2)을 만들고
/// 네트워크로 받은 머리·양손(<see cref="NetworkPlayer"/>의 Head, LeftHand, RightHand)을 따라 매 프레임 자세를 맞춘다.
/// - 머리 뼈는 받은 머리 방향 그대로, 몸통은 머리 아래에서 목이 머리에 닿게 기울고, 다리는 앉은 자세로 고정한다.
/// - 팔은 2관절 IK로 어깨에서 손까지 굽힌다 (팔꿈치는 아래·바깥·뒤쪽). 손이 팔 길이보다 멀면 팔을 늘리고 손 크기는 그대로 둔다.
/// - 팔이 절단되면(<see cref="DamageOutcome.ArmDisabled"/>) 그 팔은 위팔만 처져 남고 아래팔·손은 사라진다. 새 게임(Revive)에서 되돌린다.
/// - 모델이 있으면 원래 상자·캡슐 모양은 숨긴다. 맞는 판정은 <see cref="AvatarBody"/>의 히트박스가 그대로 맡는다.
/// - 주인(그 기기의 플레이어 본인)에게는 만들지 않는다. 네트워크에 올라오지 않은 채 씬에 둔 것은 Preview Seat로 미리 본다.
/// - 1인칭(First Person, XR Origin에 붙임): 내 좌석의 모델을 카메라와 손(손 추적 중이면 손, 아니면 컨트롤러)에 맞춰 그려 내려다보면 내 몸이 보인다.
///   시야를 가리는 머리와 팔은 숨기고 몸통·다리만 그린다 (손은 원래 컨트롤러·손 모델이 보인다). 이때는 <see cref="PlayerBody"/>의 캡슐 모양을 숨긴다.
/// 모델은 정면이 +Z, 뼈 이름이 Hips·Spine·Chest·UpperChest·Neck·Head·Left_UpperArm 등인 리그를 쓴다 (진행자 모델과 같은 리그).
/// </summary>
public class AvatarModel : MonoBehaviour
{
    [SerializeField, Tooltip("좌석별 모델 (0 = 좌석 1, 1 = 좌석 2)")] GameObject[] m_SeatModels;
    [SerializeField] Transform m_Head;
    [SerializeField] Transform m_LeftHand;
    [SerializeField] Transform m_RightHand;
    [SerializeField, Min(0.1f), Tooltip("모델 크기 배율")] float m_Scale = 1.7f;
    [SerializeField, Tooltip("엉덩이를 머리보다 뒤로(m)")] float m_HipBack = 0.08f;
    [SerializeField, Range(1f, 2.5f), Tooltip("손이 멀 때 팔을 최대 몇 배까지 늘릴지")] float m_MaxArmStretch = 1.8f;
    [SerializeField, Tooltip("팔꿈치가 향하는 쪽 (아래, 바깥, 뒤 비율)")] Vector3 m_ElbowHint = new Vector3(1f, 0.6f, 0.4f);
    [SerializeField, Tooltip("네트워크에 올라오지 않은 채 씬에 두었을 때 보여 줄 좌석 (0이면 안 보임). 에디터 미리보기용")] int m_PreviewSeat;
    [SerializeField, Tooltip("XR Origin에 붙여 내 몸으로 쓴다. 머리는 카메라, 손은 컨트롤러·손 추적, 좌석은 이 기기의 좌석")] bool m_FirstPerson;
    [SerializeField, Tooltip("1인칭에서 몸을 눈보다 뒤로 물리는 거리(m). 내려다볼 때 옷깃 안쪽 대신 가슴이 보이게")] float m_FirstPersonBack = 0.12f;
    [SerializeField, Tooltip("1인칭에서 몸을 더 내리는 거리(m). 머리가 큰 모델이라 어깨가 눈 바로 밑에 오는 것을 실제 어깨 높이에 가깝게")] float m_FirstPersonDrop = 0.12f;

    NetworkPlayer m_Player;
    GameFlowController m_Flow;
    XRInputModalityManager m_InputModality;
    Damageable m_Damageable;
    int m_ModelSeat;
    GameObject m_Model;
    Bone m_Hips, m_Spine, m_Neck, m_HeadBone, m_EyeLeft, m_EyeRight;
    Bone[] m_UpperLegs, m_LowerLegs, m_UpperArms, m_LowerArms, m_Hands;
    Vector3 m_EyeFromNeck;
    readonly bool[] m_Severed = new bool[2];

    // 뼈 하나와 처음 자세(모델 정면 +Z, 위 +Y)에서의 축
    class Bone
    {
        public Transform Transform;
        public Transform Child;
        public Vector3 LocalAlong;    // 처음 자세에서 자식 뼈 쪽 방향 (뼈 좌표)
        public Vector3 LocalForward;  // 처음 자세의 모델 정면 (뼈 좌표)
        public Vector3 LocalUp;       // 처음 자세의 위쪽 (뼈 좌표)
        public Quaternion BindLocalRotation;
        public Vector3 BindLocalScale;

        public void Aim(Vector3 along, Vector3 second, Vector3 localSecond)
        {
            if (along.sqrMagnitude < 1e-8f || second.sqrMagnitude < 1e-8f)
                return;
            Transform.rotation = Quaternion.LookRotation(along, second) * Quaternion.Inverse(Quaternion.LookRotation(LocalAlong, localSecond));
        }
    }

    void Awake()
    {
        m_Player = GetComponent<NetworkPlayer>();
        m_Damageable = GetComponent<Damageable>();
        if (m_FirstPerson)
        {
            if (TryGetComponent<XROrigin>(out var origin) && origin.Camera != null)
                m_Head = origin.Camera.transform;
            m_InputModality = GetComponentInChildren<XRInputModalityManager>(true);
            m_Flow = FindAnyObjectByType<GameFlowController>();
        }
    }

    void OnEnable()
    {
        if (m_Damageable == null)
            return;
        m_Damageable.Damaged += OnDamaged;
        m_Damageable.Revived += OnRevived;
    }

    void OnDisable()
    {
        if (m_Damageable == null)
            return;
        m_Damageable.Damaged -= OnDamaged;
        m_Damageable.Revived -= OnRevived;
    }

    void OnDamaged(BodyPart part, DamageOutcome outcome)
    {
        if (outcome == DamageOutcome.ArmDisabled)
            m_Severed[part == BodyPart.LeftArm ? 0 : 1] = true;
    }

    void OnRevived()
    {
        m_Severed[0] = false;
        m_Severed[1] = false;
    }

    // 보여 줄 좌석. 주인이면 0 (자기 아바타는 그리지 않는다)
    int WantedSeat()
    {
        if (m_FirstPerson)
            return NetworkPlayer.Local != null ? NetworkPlayer.LocalSeatNumber : m_Flow != null ? m_Flow.LocalSeat : 1;
        if (m_Player == null || !m_Player.IsSpawned)
            return m_PreviewSeat;
        return m_Player.IsOwner ? 0 : m_Player.SeatNumber;
    }

    void LateUpdate()
    {
        var seat = WantedSeat();
        if (seat != m_ModelSeat)
            Build(seat);
        if (m_Model != null && m_Head != null)
            Pose();
    }

    void Build(int seat)
    {
        if (m_Model != null)
            Destroy(m_Model);
        m_Model = null;
        m_ModelSeat = seat;
        var prefab = m_SeatModels != null && seat >= 1 && seat <= m_SeatModels.Length ? m_SeatModels[seat - 1] : null;
        if (prefab == null)
            return;

        // 처음 자세를 읽으려고 회전 없이 원점 기준으로 만든다
        m_Model = Instantiate(prefab, transform);
        m_Model.name = $"AvatarModel_Seat{seat}";
        m_Model.transform.SetPositionAndRotation(transform.position, Quaternion.identity);
        m_Model.transform.localScale = Vector3.one;

        m_Hips = Find("Hips", "Spine");
        m_Spine = Find("Spine", "Neck");
        m_Neck = Find("Neck", "Head");
        m_HeadBone = Find("Head", null);
        m_EyeLeft = Find("Left_Eye", null);
        m_EyeRight = Find("Right_Eye", null);
        m_UpperLegs = new[] { Find("Left_UpperLeg", "Left_LowerLeg"), Find("Right_UpperLeg", "Right_LowerLeg") };
        m_LowerLegs = new[] { Find("Left_LowerLeg", "Left_Foot"), Find("Right_LowerLeg", "Right_Foot") };
        m_UpperArms = new[] { Find("Left_UpperArm", "Left_LowerArm"), Find("Right_UpperArm", "Right_LowerArm") };
        m_LowerArms = new[] { Find("Left_LowerArm", "Left_Hand"), Find("Right_LowerArm", "Right_Hand") };
        m_Hands = new[] { Find("Left_Hand", "Left_MiddleProximal"), Find("Right_Hand", "Right_MiddleProximal") };

        if (m_Hips == null || m_Spine == null || m_Neck == null || m_HeadBone == null || m_UpperArms[0] == null || m_UpperArms[1] == null)
        {
            Debug.LogError($"[AvatarModel] {prefab.name}에서 필요한 뼈를 찾지 못했다", this);
            Destroy(m_Model);
            m_Model = null;
            return;
        }

        // 목에서 두 눈 가운데까지 (처음 자세, 배율 1)
        var eyes = m_EyeLeft != null && m_EyeRight != null
            ? (m_EyeLeft.Transform.position + m_EyeRight.Transform.position) * 0.5f
            : m_HeadBone.Transform.position + Vector3.up * 0.04f;
        m_EyeFromNeck = eyes - m_Neck.Transform.position;

        m_Model.transform.localScale = Vector3.one * m_Scale;
        foreach (var smr in m_Model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            smr.updateWhenOffscreen = true;   // 뼈가 처음 자세에서 멀리 움직여도 잘리지 않게

        // 원래 상자·캡슐 모양은 숨긴다 (절단면·피는 남긴다). 1인칭이면 PlayerBody가 히트박스에 붙인 캡슐만
        foreach (var shape in GetComponentsInChildren<Renderer>(true))
        {
            if (shape.transform.IsChildOf(m_Model.transform) || !(shape.name == "Shape" || shape.name == "Visor"))
                continue;
            if (m_FirstPerson && (shape.transform.parent == null || !shape.transform.parent.name.StartsWith("Hitbox_")))
                continue;
            shape.enabled = false;
        }
    }

    Bone Find(string name, string childName)
    {
        var bone = FindDeep(m_Model.transform, name);
        if (bone == null)
            return null;
        var child = childName != null ? FindDeep(bone, childName) : null;
        var inverse = Quaternion.Inverse(bone.rotation);
        return new Bone
        {
            Transform = bone,
            Child = child,
            LocalAlong = child != null ? inverse * (child.position - bone.position).normalized : Vector3.up,
            LocalForward = inverse * Vector3.forward,
            LocalUp = inverse * Vector3.up,
            BindLocalRotation = bone.localRotation,
            BindLocalScale = bone.localScale,
        };
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name)
            return root;
        foreach (Transform child in root)
        {
            var found = FindDeep(child, name);
            if (found != null)
                return found;
        }
        return null;
    }

    void Pose()
    {
        var head = m_Head.rotation;
        var forward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(m_Head.up, Vector3.up);
        forward.Normalize();
        var right = Vector3.Cross(Vector3.up, forward);
        var up = Vector3.up;

        // 몸 전체는 고개의 수평 방향을 본다. 엉덩이는 눈 아래(처음 자세 높이 차)에서 조금 뒤
        var root = m_Model.transform;
        root.rotation = Quaternion.LookRotation(forward, up);
        // 1인칭: 고개를 숙이거나 기울여도 몸이 쏠려 가슴이 눈 밑으로 오지 않게 고개의 좌우 방향만 따른다
        var neckTarget = m_Head.position - (m_FirstPerson ? root.rotation : head) * (m_EyeFromNeck * m_Scale);
        if (m_FirstPerson)
            neckTarget -= forward * m_FirstPersonBack + Vector3.up * m_FirstPersonDrop;
        var hipsTarget = neckTarget + Vector3.down * ((m_Neck.Transform.position - m_Hips.Transform.position).magnitude) - forward * m_HipBack;
        root.position += hipsTarget - m_Hips.Transform.position;

        // 다리: 앉은 자세 (허벅지는 앞으로, 정강이는 아래로)
        for (var i = 0; i < 2; i++)
        {
            m_UpperLegs[i]?.Aim(forward - up * 0.1f, up, m_UpperLegs[i].LocalForward);
            m_LowerLegs[i]?.Aim(-up + forward * 0.05f, forward, m_LowerLegs[i].LocalForward);
        }

        // 몸통: 척추를 목 목표 쪽으로 기울인다 (가슴 위 뼈는 따라온다). 길이 차이는 몸 전체를 옮겨 목을 목표에 맞춘다
        m_Spine.Aim(neckTarget - m_Spine.Transform.position, forward, m_Spine.LocalForward);
        root.position += neckTarget - m_Neck.Transform.position;

        // 목과 머리는 받은 머리 방향 그대로
        m_Neck.Aim(head * Vector3.up, head * Vector3.forward, m_Neck.LocalForward);
        m_HeadBone.Transform.rotation = Quaternion.LookRotation(head * Vector3.forward, head * Vector3.up)
            * Quaternion.Inverse(Quaternion.LookRotation(m_HeadBone.LocalForward, m_HeadBone.LocalUp));

        PoseArm(0, m_FirstPerson && GetHand(true) != null ? GetHand(true) : m_LeftHand, -1f, forward, right);
        PoseArm(1, m_FirstPerson && GetHand(false) != null ? GetHand(false) : m_RightHand, 1f, forward, right);

        // 1인칭: 머리와 팔은 시야를 가리고 컨트롤러·손 모델과 겹치므로 뼈를 모아 숨긴다 (몸통·다리만 보인다)
        if (m_FirstPerson)
        {
            m_HeadBone.Transform.localScale = m_HeadBone.BindLocalScale * 0.001f;
            foreach (var arm in m_UpperArms)
                if (arm != null)
                    arm.Transform.localScale = arm.BindLocalScale * 0.001f;
        }
    }

    // 손 추적 중이면 손, 아니면 컨트롤러 (PlayerBody, NetworkPlayer와 같다)
    Transform GetHand(bool left)
    {
        if (m_InputModality == null)
            return null;
        var hand = left ? m_InputModality.leftHand : m_InputModality.rightHand;
        var controller = left ? m_InputModality.leftController : m_InputModality.rightController;
        if (hand != null && hand.activeInHierarchy)
            return hand.transform;
        return controller != null && controller.activeInHierarchy ? controller.transform : null;
    }

    void PoseArm(int index, Transform hand, float side, Vector3 forward, Vector3 right)
    {
        var upper = m_UpperArms[index];
        var lower = m_LowerArms[index];
        var handBone = m_Hands[index];
        if (upper == null || lower == null || handBone == null)
            return;

        upper.Transform.localScale = upper.BindLocalScale;
        lower.Transform.localScale = lower.BindLocalScale;
        handBone.Transform.localScale = handBone.BindLocalScale;

        var shoulder = upper.Transform.position;
        var hint = shoulder + Vector3.down * m_ElbowHint.x + right * (side * m_ElbowHint.y) - forward * m_ElbowHint.z;

        // 절단된 팔: 위팔만 앞으로 조금 처져 남고 아래팔·손은 모은다
        if (m_Severed[index] || hand == null || !hand.gameObject.activeInHierarchy)
        {
            var hang = (Vector3.down * 0.95f + forward * 0.3f + right * (side * 0.15f)).normalized;
            upper.Aim(hang, Bend(hang, hint - shoulder), upper.LocalForward);
            lower.Transform.localRotation = lower.BindLocalRotation;
            if (m_Severed[index])
                lower.Transform.localScale = lower.BindLocalScale * 0.001f;
            return;
        }

        var scale = upper.Transform.lossyScale.x;
        var a = lower.Transform.localPosition.magnitude * scale;
        var b = handBone.Transform.localPosition.magnitude * scale;
        var toTarget = hand.position - shoulder;
        var distance = toTarget.magnitude;
        if (distance < 0.001f)
            return;

        // 손이 팔 길이보다 멀면 팔을 늘린다 (위팔을 키우면 아래팔도 커진다). 손은 원래 크기로 되돌린다
        var stretch = Mathf.Clamp(distance / ((a + b) * 0.999f), 1f, m_MaxArmStretch);
        if (stretch > 1f)
        {
            upper.Transform.localScale = upper.BindLocalScale * stretch;
            handBone.Transform.localScale = handBone.BindLocalScale / stretch;
            a *= stretch;
            b *= stretch;
        }

        // 팔꿈치 위치: 어깨-손 선분에서 hint 쪽으로
        var along = toTarget / distance;
        var reach = Mathf.Clamp(distance, Mathf.Abs(a - b) + 0.001f, a + b - 0.0001f);
        var cos = Mathf.Clamp((a * a + reach * reach - b * b) / (2f * a * reach), -1f, 1f);
        var sin = Mathf.Sqrt(1f - cos * cos);
        var pole = Vector3.ProjectOnPlane(hint - shoulder, along);
        if (pole.sqrMagnitude < 1e-6f)
            pole = Vector3.ProjectOnPlane(Vector3.down, along);
        var elbow = shoulder + along * (a * cos) + pole.normalized * (a * sin);
        var target = shoulder + along * reach;

        var upperDir = elbow - shoulder;
        var lowerDir = target - elbow;
        upper.Aim(upperDir, Bend(upperDir, lowerDir, hint - shoulder), upper.LocalForward);
        lower.Aim(lowerDir, Bend(lowerDir, -upperDir, hint - shoulder), lower.LocalForward);

        // 손: 손가락은 컨트롤러 앞쪽, 손등은 컨트롤러 위쪽
        handBone.Aim(hand.forward, hand.up, handBone.LocalUp);
    }

    // 뼈 방향(dir)에 수직이고 굽는 안쪽(toward)을 향하는 축. 팔이 펴져 있으면 팔꿈치 반대쪽(hint 반대)을 쓴다
    static Vector3 Bend(Vector3 dir, Vector3 toward, Vector3 hint)
    {
        var bend = Vector3.ProjectOnPlane(toward, dir);
        if (bend.sqrMagnitude > 1e-6f)
            return bend;
        return -Vector3.ProjectOnPlane(hint, dir);
    }

    static Vector3 Bend(Vector3 dir, Vector3 hint) => Bend(dir, Vector3.zero, hint);
}
