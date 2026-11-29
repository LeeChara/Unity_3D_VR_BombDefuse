using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// 쏜 것을 알 수 있게 하는 이펙트.
/// 방아쇠: 공이치기 소리 + 약한 진동.
/// 실탄: 발사음 + 강한 진동 + 큰 반동 + 총구 섬광(빛) + 궤적(선) + 맞은 지점 표시(작은 구).
/// 공포탄(빈 약실): 딸깍 소리 + 중간 진동 + 작은 반동 + 총구에서 퍼지는 회색 연기 표시.
/// 소리 클립 칸이 비어 있으면 그 소리는 나지 않는다.
/// </summary>
[RequireComponent(typeof(Gun))]
public class GunEffects : MonoBehaviour
{
    static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");

    [SerializeField, Tooltip("궤적을 그릴 LineRenderer (월드 좌표)")] LineRenderer m_Tracer;
    [SerializeField, Tooltip("총구 섬광 빛. 평소에는 꺼 둔다")] Light m_MuzzleFlash;
    [SerializeField, Tooltip("반동으로 흔들 모델 (총 자식). 콜라이더와 함께 움직인다")] Transform m_Model;

    [Header("Timing")]
    [SerializeField] float m_TracerDuration = 0.15f;
    [SerializeField] float m_FlashDuration = 0.06f;
    [SerializeField] float m_ImpactDuration = 0.4f;
    [SerializeField] float m_BlankDuration = 0.35f;

    [Header("Marker")]
    [SerializeField, Tooltip("맞은 지점에 띄울 구의 크기(m)")] float m_ImpactSize = 0.04f;
    [SerializeField] Color m_ImpactColor = new Color(1f, 0.55f, 0.1f);
    [SerializeField, Tooltip("공포탄일 때 총구에서 퍼지는 구의 처음·마지막 크기(m)")] Vector2 m_BlankSize = new Vector2(0.02f, 0.09f);
    [SerializeField] Color m_BlankColor = new Color(0.75f, 0.75f, 0.75f);

    [Header("Recoil (반동: 총구가 들리는 각도, 뒤로 밀리는 거리, 돌아오는 시간)")]
    [SerializeField] float m_LiveKickAngle = 20f;
    [SerializeField] float m_LiveKickBack = 0.03f;
    [SerializeField] float m_LiveKickDuration = 0.2f;
    [SerializeField] float m_BlankKickAngle = 6f;
    [SerializeField] float m_BlankKickBack = 0.008f;
    [SerializeField] float m_BlankKickDuration = 0.12f;

    [Header("Haptics (세기 0~1, 시간 초)")]
    [SerializeField] Vector2 m_HammerHaptic = new Vector2(0.25f, 0.04f);
    [SerializeField] Vector2 m_BlankHaptic = new Vector2(0.6f, 0.08f);
    [SerializeField] Vector2 m_LiveHaptic = new Vector2(1f, 0.25f);

    [Header("Sound (비워 두면 소리 없음)")]
    [SerializeField] AudioClip m_HammerClip;
    [SerializeField] AudioClip m_LiveClip;
    [SerializeField, Tooltip("빈 약실에서 공이가 떨어지는 딸깍 소리. 실눈의 먹먹함을 받지 않아 또렷하게 들린다 (비우면 소리 없음)")] AudioClip m_DryFireClip;
    [SerializeField, Range(0f, 1f)] float m_Volume = 0.9f;
    [SerializeField, Range(0f, 1f)] float m_DryFireVolume = 1f;

    Gun m_Gun;
    AudioSource m_Audio;
    AudioSource m_DryFireAudio;
    Transform m_Marker;
    Renderer m_MarkerRenderer;
    MaterialPropertyBlock m_Block;
    float m_TracerHideTime;
    float m_FlashHideTime;
    float m_MarkerStartTime;
    float m_MarkerDuration;
    Vector2 m_MarkerSize;

    Vector3 m_ModelRestPosition;
    Quaternion m_ModelRestRotation;
    Vector3 m_KickAxis;
    Vector3 m_KickBackDirection;
    float m_KickStartTime;
    float m_KickDuration;
    float m_KickAngle;
    float m_KickBack;

    void Awake()
    {
        m_Gun = GetComponent<Gun>();
        m_Block = new MaterialPropertyBlock();

        if (m_Tracer != null)
            m_Tracer.enabled = false;
        if (m_MuzzleFlash != null)
            m_MuzzleFlash.enabled = false;

        // 맞은 지점 표시는 총이 움직여도 제자리에 있어야 해서 총 밖(씬 최상위)에 둔다
        var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = $"{name}_ShotMarker";
        Destroy(marker.GetComponent<Collider>());
        m_MarkerRenderer = marker.GetComponent<Renderer>();
        if (m_Tracer != null)
            m_MarkerRenderer.sharedMaterial = m_Tracer.sharedMaterial;   // 빛을 받지 않는 Unlit 재질을 같이 쓴다
        m_MarkerRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        m_Marker = marker.transform;
        marker.SetActive(false);

        m_Audio = gameObject.AddComponent<AudioSource>();
        m_Audio.playOnAwake = false;
        m_Audio.spatialBlend = 1f;
        m_Audio.minDistance = 0.5f;
        m_Audio.maxDistance = 15f;

        // 방아쇠 소리(공이치기·빈 약실)는 듣는 쪽 필터(실눈의 먹먹함)를 건너뛴다
        m_DryFireAudio = gameObject.AddComponent<AudioSource>();
        m_DryFireAudio.playOnAwake = false;
        m_DryFireAudio.spatialBlend = 1f;
        m_DryFireAudio.minDistance = 0.5f;
        m_DryFireAudio.maxDistance = 15f;
        m_DryFireAudio.bypassListenerEffects = true;

        if (m_Model != null)
        {
            m_ModelRestPosition = m_Model.localPosition;
            m_ModelRestRotation = m_Model.localRotation;
        }
    }

    void OnDestroy()
    {
        if (m_Marker != null)
            Destroy(m_Marker.gameObject);
    }

    void OnEnable()
    {
        m_Gun.HammerCocked += OnHammerCocked;
        m_Gun.Fired += OnFired;
    }

    void OnDisable()
    {
        m_Gun.HammerCocked -= OnHammerCocked;
        m_Gun.Fired -= OnFired;
        if (m_Tracer != null)
            m_Tracer.enabled = false;
        if (m_MuzzleFlash != null)
            m_MuzzleFlash.enabled = false;
        if (m_Marker != null)
            m_Marker.gameObject.SetActive(false);
        m_KickDuration = 0f;
        if (m_Model != null)
            m_Model.SetLocalPositionAndRotation(m_ModelRestPosition, m_ModelRestRotation);
    }

    void OnHammerCocked()
    {
        // 방아쇠 쪽 소리라 빈 약실 소리와 같이 먹먹함을 받지 않는다
        if (m_HammerClip != null)
            m_DryFireAudio.PlayOneShot(m_HammerClip, m_Volume * 0.6f);
        Haptic(m_HammerHaptic);
    }

    void OnFired(Gun.ShotResult result)
    {
        if (!result.IsLive)
        {
            // 빈 약실: 탄이 없으니 공이가 떨어지는 딸깍 소리만 난다
            if (m_DryFireClip != null)
                m_DryFireAudio.PlayOneShot(m_DryFireClip, m_DryFireVolume);
            Haptic(m_BlankHaptic);
            Kick(m_BlankKickAngle, m_BlankKickBack, m_BlankKickDuration);
            ShowMarker(result.Origin, m_BlankSize, m_BlankColor, m_BlankDuration);
            return;
        }

        if (m_LiveClip != null)
            m_Audio.PlayOneShot(m_LiveClip, m_Volume);
        Haptic(m_LiveHaptic);
        Kick(m_LiveKickAngle, m_LiveKickBack, m_LiveKickDuration);

        if (m_Tracer != null)
        {
            m_Tracer.positionCount = 2;
            m_Tracer.SetPosition(0, result.Origin);
            m_Tracer.SetPosition(1, result.EndPoint);
            m_Tracer.enabled = true;
            m_TracerHideTime = Time.time + m_TracerDuration;
        }

        if (m_MuzzleFlash != null)
        {
            m_MuzzleFlash.enabled = true;
            m_FlashHideTime = Time.time + m_FlashDuration;
        }

        if (result.DidHit)
            ShowMarker(result.EndPoint, new Vector2(m_ImpactSize, m_ImpactSize), m_ImpactColor, m_ImpactDuration);
    }

    void Haptic(Vector2 amplitudeAndDuration)
    {
        if (m_Gun.HoldingHand is XRBaseInputInteractor hand)
            hand.SendHapticImpulse(amplitudeAndDuration.x, amplitudeAndDuration.y);
    }

    void Kick(float angle, float back, float duration)
    {
        if (m_Model == null || duration <= 0f)
            return;

        // 총구 방향(모델 기준)에서 위로 들리는 회전축과 뒤쪽을 구한다
        var forward = transform.InverseTransformDirection(m_Gun.Muzzle.forward);
        var up = transform.InverseTransformDirection(m_Gun.Muzzle.up);
        m_KickAxis = Vector3.Cross(forward, up).normalized;
        m_KickBackDirection = -forward;
        m_KickAngle = angle;
        m_KickBack = back;
        m_KickDuration = duration;
        m_KickStartTime = Time.time;
    }

    void ShowMarker(Vector3 position, Vector2 size, Color color, float duration)
    {
        m_Marker.position = position;
        m_Marker.localScale = Vector3.one * size.x;
        m_Block.SetColor(k_BaseColor, color);
        m_MarkerRenderer.SetPropertyBlock(m_Block);
        m_Marker.gameObject.SetActive(true);
        m_MarkerStartTime = Time.time;
        m_MarkerDuration = duration;
        m_MarkerSize = size;
    }

    void Update()
    {
        if (m_Tracer != null && m_Tracer.enabled && Time.time >= m_TracerHideTime)
            m_Tracer.enabled = false;
        if (m_MuzzleFlash != null && m_MuzzleFlash.enabled && Time.time >= m_FlashHideTime)
            m_MuzzleFlash.enabled = false;

        if (m_Marker.gameObject.activeSelf)
        {
            var t = m_MarkerDuration > 0f ? (Time.time - m_MarkerStartTime) / m_MarkerDuration : 1f;
            if (t >= 1f)
                m_Marker.gameObject.SetActive(false);
            else
                m_Marker.localScale = Vector3.one * Mathf.Lerp(m_MarkerSize.x, m_MarkerSize.y, t);
        }

        UpdateKick();
    }

    void UpdateKick()
    {
        if (m_Model == null || m_KickDuration <= 0f)
            return;

        // 순간 튀었다가 점점 원래 자리로 돌아온다
        var t = (Time.time - m_KickStartTime) / m_KickDuration;
        if (t >= 1f)
        {
            m_KickDuration = 0f;
            m_Model.SetLocalPositionAndRotation(m_ModelRestPosition, m_ModelRestRotation);
            return;
        }

        var weight = (1f - t) * (1f - t);
        var rotation = Quaternion.AngleAxis(m_KickAngle * weight, m_KickAxis);
        m_Model.SetLocalPositionAndRotation(
            m_ModelRestPosition + m_KickBackDirection * (m_KickBack * weight),
            rotation * m_ModelRestRotation);
    }
}
