using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// 총을 손에 쥔 동안 손이 떨린다. 손잡이 기준점(attachTransform)을 조금씩 흔들어 총 전체가 손 안에서 떨리고, 조준도 같이 흔들린다.
/// 빠른 잔떨림에 느리게 크게 흔들리는 흔들림을 섞어서 조준이 한 곳에 머물지 않는다 (맞히기 어렵게).
/// 오래 쥐고 있을수록 조금씩 더 떨린다. 총 위치는 네트워크로 가므로 상대 화면에서도 떨린다.
/// </summary>
[RequireComponent(typeof(Gun), typeof(XRGrabInteractable))]
public class GunTremor : MonoBehaviour
{
    [SerializeField, Min(0f), Tooltip("잔떨림 거리(mm)")] float m_PositionAmount = 4f;
    [SerializeField, Min(0f), Tooltip("잔떨림 각도(도)")] float m_AngleAmount = 1.5f;
    [SerializeField, Min(0.1f), Tooltip("잔떨림 빠르기(회/초)")] float m_Frequency = 8f;
    [SerializeField, Min(0f), Tooltip("느린 흔들림 각도(도). 조준이 천천히 크게 벗어난다")] float m_SwayAngle = 3f;
    [SerializeField, Min(0.05f), Tooltip("느린 흔들림 빠르기(회/초)")] float m_SwayFrequency = 0.6f;
    [SerializeField, Min(1f), Tooltip("오래 쥐면 이 배까지 커진다")] float m_MaxGrowth = 1.8f;
    [SerializeField, Min(0.1f), Tooltip("이 시간(초) 동안 쥐고 있으면 가장 크게 떨린다")] float m_GrowthTime = 15f;
    [SerializeField, Min(0.01f), Tooltip("잡거나 놓을 때 떨림이 들어오고 빠지는 시간(초)")] float m_FadeTime = 0.4f;

    Gun m_Gun;
    Transform m_Attach;
    Vector3 m_RestPosition;
    Quaternion m_RestRotation;
    float m_Weight;
    float m_HeldTime;
    float m_Seed;

    void Awake()
    {
        m_Gun = GetComponent<Gun>();
        var grab = GetComponent<XRGrabInteractable>();
        m_Attach = grab.attachTransform;
        if (m_Attach == null)
        {
            Debug.LogWarning("[GunTremor] 손잡이 기준점(attachTransform)이 없어 떨림을 끈다", this);
            enabled = false;
            return;
        }

        m_RestPosition = m_Attach.localPosition;
        m_RestRotation = m_Attach.localRotation;
        m_Seed = Random.value * 100f;
    }

    void OnDisable()
    {
        if (m_Attach != null)
            m_Attach.SetLocalPositionAndRotation(m_RestPosition, m_RestRotation);
        m_Weight = 0f;
        m_HeldTime = 0f;
    }

    void Update()
    {
        var holding = m_Gun.IsEquipped;
        m_HeldTime = holding ? m_HeldTime + Time.deltaTime : 0f;
        m_Weight = Mathf.MoveTowards(m_Weight, holding ? 1f : 0f, Time.deltaTime / m_FadeTime);
        if (m_Weight <= 0f)
        {
            m_Attach.SetLocalPositionAndRotation(m_RestPosition, m_RestRotation);
            return;
        }

        var amount = m_Weight * Mathf.Lerp(1f, m_MaxGrowth, Mathf.Clamp01(m_HeldTime / m_GrowthTime));
        var t = Time.time * m_Frequency;
        var s = Time.time * m_SwayFrequency;
        // 잔떨림 (빠르게 작게)
        var offset = new Vector3(Noise(t, 0f), Noise(t, 1f), Noise(t, 2f) * 0.5f);
        var shake = new Vector3(Noise(t, 5f), Noise(t, 6f), Noise(t, 8f) * 0.5f) * m_AngleAmount;
        // 느린 흔들림 (총구가 위아래·좌우로 천천히 벗어난다)
        var sway = new Vector3(Noise(s, 11f), Noise(s, 12f), 0f) * m_SwayAngle;
        m_Attach.SetLocalPositionAndRotation(
            m_RestPosition + offset * (m_PositionAmount * 0.001f * amount),
            m_RestRotation * Quaternion.Euler((shake + sway) * amount));
    }

    // -1 ~ 1
    float Noise(float t, float channel) => Mathf.PerlinNoise(t, m_Seed + channel * 17.3f) * 2f - 1f;
}
