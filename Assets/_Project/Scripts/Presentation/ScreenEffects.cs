using System.Collections;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 시야에 붙는 화면 효과. 이 기기 사람의 눈 앞에만 그린다.
/// - 중상: 시야 가장자리가 붉게 어두워지고 심장박동처럼 뛴다 (자기 좌석의 <c>player_wounded</c>부터 새 게임까지).
/// - 표적: 사수 턴 동안 총을 맞을 사람(<c>gun_handover</c>의 Target)이면 시야 가장자리가 어둡게 빨리 뛴다.
/// - 사격 실눈·먹먹함: 내 공격 턴이 되면(<c>gun_handover</c>의 사수가 이 기기 좌석) 총을 잡기 전부터, 그리고 총을 손에 쥔 동안
///   네 방향에서 어둠이 서서히 좁혀 들어와 실눈을 뜬 것처럼 가운데 타원만 또렷하고, 가운데도 살짝 어두워지며,
///   바깥으로 갈수록 흐려진다 (흐림은 URP Full Screen Pass + SquintBlur 셰이더, 투명 물체 전에 그려서 자막·안내는 또렷하다).
///   같은 속도로 귀가 먹먹해진다 (듣는 쪽 저역 필터).
///   총을 잡으면 <see cref="m_SquintGrabCloseTime"/>(5초)에 걸쳐 서서히 다 가늘어진다. 쏠 수 있는 시점은 총의 발사 대기 시간(<see cref="Gun.GrabFireDelay"/>)이 정하고, 실눈이 덜 찼어도 쏠 수 있다.
///   턴이 끝나고 총을 놓으면 다시 뜨고 들린다.
/// - 쏜 뒤 여운: 실탄을 쏜 사람은 총을 놓아도 실눈이 남았다가 몇 초에 걸쳐 걷히며, 쏜 직후 귀가 '삐-' 울린다.
/// - 사망: 자기 좌석이 죽으면(<c>player_died</c>) 화면이 거의 검게 덮인다.
/// - 엔딩: 승자가 정해지면(<c>player_won</c>) 가운데에 결과 글자를 띄운다. 상대가 나가면(<c>opponent_disconnected</c>) 그 사실도 적는다.
/// - 인트로: 새 게임(<c>Seating</c>)은 검은 화면에서 서서히 밝아지며 시작한다. 로비로 돌아가면 화면을 걷는다.
/// 진행자 자막보다 뒤에 그려서 자막은 항상 읽을 수 있다. 결과 글자는 자막보다 앞에 그린다.
/// </summary>
public class ScreenEffects : MonoBehaviour
{
    [SerializeField] GameFlowController m_Flow;
    [SerializeField, Tooltip("깊이 검사를 끈 UI 재질 (Art/Material/UIOverlay)")] Material m_OverlayMaterial;
    [SerializeField, Tooltip("결과 글자의 글꼴을 자막에서 가져온다")] HostSubtitle m_Subtitle;

    [Header("중상")]
    [SerializeField] Color m_WoundColor = new Color(0.35f, 0f, 0f, 1f);
    [SerializeField, Range(0f, 1f), Tooltip("가장자리가 가장 진할 때 불투명도")] float m_WoundStrength = 0.85f;
    [SerializeField, Range(0f, 1f), Tooltip("박동 사이에 약해지는 정도")] float m_WoundPulse = 0.25f;
    [SerializeField, Tooltip("분당 심장박동 수")] float m_HeartRate = 70f;
    [SerializeField, Range(0f, 90f), Tooltip("시선에서 이 각도(도)까지는 맑다")] float m_ClearAngle = 15f;
    [SerializeField, Range(0f, 90f), Tooltip("시선에서 이 각도(도)부터 가장 진하다")] float m_FullAngle = 48f;

    [Header("표적")]
    [SerializeField, Tooltip("사수 턴 동안 총을 맞을 사람(대상) 시야 가장자리 색")] Color m_TargetColor = new Color(0f, 0f, 0f, 1f);
    [SerializeField, Range(0f, 1f)] float m_TargetStrength = 0.7f;
    [SerializeField, Tooltip("표적일 때 분당 박동 수")] float m_TargetHeartRate = 100f;

    [Header("사격 실눈·먹먹함")]
    [SerializeField, Tooltip("쏘는 총. 비우면 씬에서 찾는다")] Gun m_Gun;
    [SerializeField, Min(0.01f), Tooltip("공격 턴이 시작된 뒤 (총을 잡기 전) 눈이 다 가늘어질 때까지 시간(초)")] float m_SquintCloseTime = 4f;
    [SerializeField, Min(0.01f), Tooltip("총을 잡은 뒤 효과가 없는 상태에서 가장 가늘어질 때까지 시간(초). 흐림·어둠·먹먹함이 이만큼에 걸쳐 차오른다")] float m_SquintGrabCloseTime = 5f;
    [SerializeField, Min(0.01f), Tooltip("총을 놓은 뒤 다시 눈을 뜨는 시간(초)")] float m_SquintOpenTime = 0.8f;
    [SerializeField] Color m_SquintColor = Color.black;
    [SerializeField, Range(0f, 1f), Tooltip("가장 가늘게 떴을 때 바깥쪽 어둠 불투명도")] float m_SquintStrength = 0.9f;
    [SerializeField, Range(1f, 45f), Tooltip("가늘게 떴을 때 시선 좌우로 맑게 남는 각도(도). 네 방향 타원")] float m_SquintClearAngleH = 16f;
    [SerializeField, Range(1f, 45f), Tooltip("가늘게 떴을 때 시선 위아래로 맑게 남는 각도(도)")] float m_SquintClearAngleV = 11f;
    [SerializeField, Range(1.1f, 5f), Tooltip("맑은 타원의 이 배 거리에서 가장 진해진다")] float m_SquintSoftness = 2.6f;
    [SerializeField, Range(0f, 1f), Tooltip("가장 가늘게 떴을 때 가운데도 이만큼 어두워진다")] float m_SquintCenterDim = 0.25f;
    [SerializeField, Tooltip("흐림을 그리는 URP 렌더러 기능 (Full Screen Pass, SquintBlur 재질). 실눈일 때만 켠다. 비우면 흐림 없음")]
    UnityEngine.Rendering.Universal.ScriptableRendererFeature m_SquintBlurFeature;
    [SerializeField, Range(0f, 0.05f), Tooltip("가장 가늘게 떴을 때 가운데 흐림 (화면 높이 비율)")] float m_SquintCenterBlur = 0.004f;
    [SerializeField, Range(0f, 0.1f), Tooltip("가장 가늘게 떴을 때 가장자리 흐림 (화면 높이 비율)")] float m_SquintEdgeBlur = 0.016f;
    [SerializeField, Tooltip("실눈과 함께 귀가 먹먹해지는지")] bool m_Muffle = true;
    [SerializeField, Range(100f, 5000f), Tooltip("가장 먹먹할 때 남는 소리 높이(Hz). 낮을수록 더 막힌 소리")] float m_MuffleCutoff = 700f;
    [SerializeField, Range(1f, 5f), Tooltip("막힌 소리 끝이 울리는 정도")] float m_MuffleResonance = 1.2f;

    [Header("쏜 뒤 여운 (쏜 사람만)")]
    [SerializeField, Range(0f, 1f), Tooltip("실탄을 쏜 직후 남는 실눈 정도 (1 = 가장 가늘게)")] float m_AfterShotSquint = 0.7f;
    [SerializeField, Min(0.01f), Tooltip("쏜 뒤 남은 실눈이 다 걷힐 때까지 시간(초)")] float m_AfterShotDuration = 6f;
    [SerializeField, Tooltip("쏜 직후 귀 울림 (Audio/EarRinging). 먹먹함 필터를 받지 않는다")] AudioClip m_RingingClip;
    [SerializeField, Range(0f, 1f)] float m_RingingVolume = 0.6f;

    [Header("사망·인트로")]
    [SerializeField] Color m_DeathColor = new Color(0.08f, 0f, 0f, 1f);
    [SerializeField, Range(0f, 1f)] float m_DeathStrength = 0.9f;
    [SerializeField, Min(0f)] float m_DeathFadeDuration = 1.2f;
    [SerializeField, Min(0f), Tooltip("새 게임이 검은 화면에서 밝아지는 시간(초)")] float m_IntroFadeDuration = 2.5f;

    [Header("엔딩")]
    [SerializeField] string m_WinText = "생존";
    [SerializeField] string m_LoseText = "사망";
    [SerializeField] string m_OpponentLeftText = "상대가 떠났다";
    [SerializeField] Color m_WinColor = new Color(0.9f, 0.85f, 0.75f);
    [SerializeField] Color m_LoseColor = new Color(0.75f, 0.08f, 0.05f);

    const float k_CanvasDistance = 0.3f;
    const float k_CanvasSize = 1.6f;
    const float k_TextDistance = 1.2f;

    Image m_Vignette;
    Image m_Fade;
    RawImage m_SquintVignette;
    Image m_SquintDim;
    Camera m_EyeCamera;
    float m_SquintWeight;
    static readonly int k_BlurAmountId = Shader.PropertyToID("_SquintBlurAmount");
    static readonly int k_BlurClearId = Shader.PropertyToID("_SquintBlurClear");
    static readonly int k_BlurParamsId = Shader.PropertyToID("_SquintBlurParams");
    AudioLowPassFilter m_MuffleFilter;
    float m_AfterShotWeight;
    AudioSource m_RingingAudio;
    TMP_Text m_ResultText;
    GameObject m_ResultPanel;
    bool m_Wounded;
    float m_WoundWeight;
    bool m_Targeted;
    bool m_MyShooterTurn;
    float m_TargetWeight;
    Coroutine m_FadeRoutine;
    bool m_OpponentLeft;

    void Start()
    {
        var origin = FindAnyObjectByType<XROrigin>();
        var eye = origin != null && origin.Camera != null ? origin.Camera.transform : Camera.main != null ? Camera.main.transform : null;
        if (eye == null)
        {
            Debug.LogWarning("[ScreenEffects] 카메라를 찾지 못해 화면 효과를 끈다", this);
            enabled = false;
            return;
        }

        var overlay = CreateCanvas("ScreenEffects", eye, k_CanvasDistance, -1);
        m_Vignette = CreateImage(overlay, "Vignette", CreateVignetteSprite());
        // 실눈: 가운데를 살짝 어둡게 하는 막 위에, 가운데 타원만 맑고 네 방향이 어두운 그림을 얹는다
        m_SquintDim = CreateImage(overlay, "SquintDim", null);
        m_SquintVignette = CreateSquintVignette(overlay);
        m_EyeCamera = eye.GetComponent<Camera>();
        m_Fade = CreateImage(overlay, "Fade", null);
        SetAlpha(m_Vignette, 0f);
        SetAlpha(m_Fade, 0f);
        UpdateSquint();

        if (m_Gun == null)
            m_Gun = FindAnyObjectByType<Gun>(FindObjectsInactive.Include);   // 총은 지급 전까지 꺼져 있다

        // 먹먹함: 듣는 쪽(AudioListener)에 저역 필터를 달면 이 기기에서 들리는 소리가 모두 막힌다
        var listener = FindAnyObjectByType<AudioListener>();
        if (listener != null)
        {
            m_MuffleFilter = listener.GetComponent<AudioLowPassFilter>();
            if (m_MuffleFilter == null)
                m_MuffleFilter = listener.gameObject.AddComponent<AudioLowPassFilter>();
            m_MuffleFilter.enabled = false;
        }

        // 귀 울림은 머릿속 소리라 귀 앞에서 바로, 먹먹함 필터 없이 낸다.
        // 카메라에는 먹먹함 필터가 붙어 있어서 (같은 오브젝트의 필터는 그 소리에도 걸린다) 따로 자식을 만든다
        var ringing = new GameObject("EarRinging");
        ringing.transform.SetParent(eye, false);
        m_RingingAudio = ringing.AddComponent<AudioSource>();
        m_RingingAudio.playOnAwake = false;
        m_RingingAudio.spatialBlend = 0f;
        m_RingingAudio.bypassListenerEffects = true;
        if (m_Gun != null)
            m_Gun.Fired += OnFired;

        var result = CreateCanvas("EndingText", eye, k_TextDistance, 1);
        m_ResultPanel = result.gameObject;
        m_ResultText = CreateText(result);
        m_ResultPanel.SetActive(false);

        if (m_Flow != null)
            m_Flow.StateMachine.StateChanged += OnStateChanged;
        GameEvents.Raised += OnEvent;
    }

    void OnDisable() => SetBlur(0f, 1f);

    void OnDestroy()
    {
        if (m_Flow != null)
            m_Flow.StateMachine.StateChanged -= OnStateChanged;
        GameEvents.Raised -= OnEvent;
        if (m_Gun != null)
            m_Gun.Fired -= OnFired;
    }

    // 실탄을 쏜 사람(이 기기의 공격 턴이거나 이 기기가 총을 쥔 상태)만 쏜 뒤 실눈이 조금 남고 귀가 울린다
    void OnFired(Gun.ShotResult result)
    {
        if (!result.IsLive || !(m_MyShooterTurn || m_Gun.IsEquipped))
            return;
        m_AfterShotWeight = 1f;
        if (m_RingingClip != null)
        {
            m_RingingAudio.Stop();
            m_RingingAudio.clip = m_RingingClip;
            m_RingingAudio.volume = m_RingingVolume;
            m_RingingAudio.Play();
        }
    }

    int LocalSeat => m_Flow != null ? m_Flow.LocalSeat : 1;

    void OnEvent(GameEvent gameEvent)
    {
        switch (gameEvent.Name)
        {
            case "player_wounded" when gameEvent.Player == LocalSeat:
                m_Wounded = true;
                break;
            case "gun_handover":
                m_Targeted = gameEvent.Target == LocalSeat;
                m_MyShooterTurn = gameEvent.Player == LocalSeat;
                break;
            case "player_died" when gameEvent.Player == LocalSeat:
                m_Wounded = false;
                FadeTo(m_DeathColor, m_DeathStrength, m_DeathFadeDuration);
                break;
            case "opponent_disconnected":
                m_OpponentLeft = true;
                break;
            case "player_won":
                ShowResult(gameEvent.Player == LocalSeat);
                break;
        }
    }

    void OnStateChanged(GameState previous, GameState next)
    {
        // 표적 표시와 공격 턴 실눈은 총이 나와 있는 동안만
        if (next != GameState.GunHandover && next != GameState.ShooterTurn)
        {
            m_Targeted = false;
            m_MyShooterTurn = false;
        }

        switch (next)
        {
            case GameState.Seating:
                // 새 게임: 검은 화면에서 밝아진다
                ResetForNewGame();
                SetFade(Color.black, 1f);
                FadeTo(Color.black, 0f, m_IntroFadeDuration);
                break;
            case GameState.Lobby:
                ResetForNewGame();
                FadeTo(m_Fade.color, 0f, 1f);
                break;
        }
    }

    void ResetForNewGame()
    {
        m_Wounded = false;
        m_OpponentLeft = false;
        m_AfterShotWeight = 0f;
        if (m_RingingAudio != null)
            m_RingingAudio.Stop();
        m_ResultPanel.SetActive(false);
    }

    void ShowResult(bool won)
    {
        var text = won ? m_WinText : m_LoseText;
        if (m_OpponentLeft)
            text = $"{text}\n<size=45%>{m_OpponentLeftText}</size>";
        m_ResultText.text = text;
        m_ResultText.color = won ? m_WinColor : m_LoseColor;
        m_ResultPanel.SetActive(true);
    }

    void Update()
    {
        if (m_Vignette == null)
            return;

        // 중상이 되면 서서히 들어오고, 박동마다 진해졌다 옅어진다. 표적이 되면 가장자리가 어둡게 빨리 뛴다
        m_WoundWeight = Mathf.MoveTowards(m_WoundWeight, m_Wounded ? 1f : 0f, Time.deltaTime / 0.8f);
        m_TargetWeight = Mathf.MoveTowards(m_TargetWeight, m_Targeted ? 1f : 0f, Time.deltaTime / 0.6f);
        var rate = Mathf.Lerp(m_HeartRate, m_TargetHeartRate, m_TargetWeight);
        var beat = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(Time.time * rate / 60f * Mathf.PI * 2f), 4f);
        var pulse = 1f - m_WoundPulse + m_WoundPulse * beat;
        var woundAlpha = m_WoundWeight * m_WoundStrength;
        var targetAlpha = m_TargetWeight * m_TargetStrength;
        // 중상이면 붉게, 아니면 표적 색으로
        var color = m_Wounded ? m_WoundColor : Color.Lerp(m_WoundColor, m_TargetColor, m_TargetWeight);
        m_Vignette.color = new Color(color.r, color.g, color.b, Mathf.Max(woundAlpha, targetAlpha) * pulse);

        // 내 공격 턴이거나 이 기기의 손이 총을 쥐고 있는 동안 (상대 기기의 총은 잡을 수 없으므로 사수에게만 보인다)
        var holding = m_Gun != null && m_Gun.IsEquipped;
        var squinting = m_MyShooterTurn || holding;
        // 쏜 뒤에는 총을 놓아도 실눈이 조금 남았다가 서서히 걷힌다 (먹먹함도 그만큼 조금 남는다)
        m_AfterShotWeight = Mathf.MoveTowards(m_AfterShotWeight, 0f, Time.deltaTime / m_AfterShotDuration);
        var afterShot = m_AfterShotSquint * m_AfterShotWeight;
        var squintTarget = squinting ? 1f : afterShot;
        if (m_SquintWeight > squintTarget)
            m_SquintWeight = Mathf.Max(squintTarget, m_SquintWeight - Time.deltaTime / m_SquintOpenTime);
        else
            m_SquintWeight = Mathf.MoveTowards(m_SquintWeight, squintTarget, Time.deltaTime / (holding ? m_SquintGrabCloseTime : squinting ? m_SquintCloseTime : m_SquintOpenTime));
        UpdateSquint();
        UpdateMuffle(Mathf.SmoothStep(0f, 1f, m_SquintWeight));
    }

    // 귀도 눈과 같은 속도로 막힌다. 소리 높이는 귀에 고르게 들리도록 로그로 옮긴다
    void UpdateMuffle(float weight)
    {
        if (m_MuffleFilter == null)
            return;
        weight = m_Muffle ? weight : 0f;
        m_MuffleFilter.enabled = weight > 0.001f;
        m_MuffleFilter.cutoffFrequency = Mathf.Exp(Mathf.Lerp(Mathf.Log(22000f), Mathf.Log(m_MuffleCutoff), weight));
        m_MuffleFilter.lowpassResonanceQ = Mathf.Lerp(1f, m_MuffleResonance, weight);
    }

    // 네 방향 어둠이 화면 밖에서 시선 쪽으로 좁혀 들어오고, 가운데도 살짝 어두워지고, 바깥일수록 흐려진다.
    // 0이면 아무것도 없고, 1이면 맑은 타원(좌우 m_SquintClearAngleH, 위아래 m_SquintClearAngleV)만 남는다
    void UpdateSquint()
    {
        var weight = Mathf.SmoothStep(0f, 1f, m_SquintWeight);
        var visible = weight > 0.001f;
        m_SquintVignette.enabled = visible;
        m_SquintDim.enabled = visible;
        // 맑은 타원 크기 배율: 막 감기 시작할 때는 화면 밖까지 넓다가 1로 좁혀진다
        var clearScale = 1f + 4f * (1f - weight) * (1f - weight);
        SetBlur(weight, clearScale);
        if (!visible)
            return;

        // 그림을 확대해 보여 주면 맑은 타원이 커진다 (그림 밖은 가장자리 색, 곧 가장 진한 어둠이 이어진다)
        var size = 1f / clearScale;
        m_SquintVignette.uvRect = new Rect(0.5f - size * 0.5f, 0.5f - size * 0.5f, size, size);
        m_SquintVignette.color = new Color(m_SquintColor.r, m_SquintColor.g, m_SquintColor.b, m_SquintStrength * weight);
        m_SquintDim.color = new Color(m_SquintColor.r, m_SquintColor.g, m_SquintColor.b, m_SquintCenterDim * weight);
    }

    // 흐림 셰이더에 값을 넣고, 실눈일 때만 렌더러 기능을 켠다 (꺼 두면 성능 부담이 없다)
    void SetBlur(float weight, float clearScale)
    {
        var on = m_SquintBlurFeature != null && weight > 0.001f && m_SquintEdgeBlur > 0f;
        if (m_SquintBlurFeature != null && m_SquintBlurFeature.isActive != on)
            m_SquintBlurFeature.SetActive(on);
        if (!on)
            return;

        // 맑은 타원을 눈 화면 비율로 바꾼다 (화면 반 = 1)
        var tanX = 1f;
        var tanY = 1f;
        if (m_EyeCamera != null)
        {
            var projection = m_EyeCamera.stereoEnabled ? m_EyeCamera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) : m_EyeCamera.projectionMatrix;
            tanX = 1f / projection.m00;
            tanY = 1f / projection.m11;
        }
        var axisX = Mathf.Tan(m_SquintClearAngleH * Mathf.Deg2Rad) / tanX;
        var axisY = Mathf.Tan(m_SquintClearAngleV * Mathf.Deg2Rad) / tanY;
        Shader.SetGlobalFloat(k_BlurAmountId, weight);
        Shader.SetGlobalFloat(k_BlurClearId, clearScale);
        Shader.SetGlobalVector(k_BlurParamsId, new Vector4(m_SquintCenterBlur, m_SquintEdgeBlur, axisX, axisY));
    }

    // ── 덮개 ──

    void FadeTo(Color color, float alpha, float duration)
    {
        if (m_FadeRoutine != null)
            StopCoroutine(m_FadeRoutine);
        m_FadeRoutine = StartCoroutine(FadeRoutine(color, alpha, duration));
    }

    IEnumerator FadeRoutine(Color color, float targetAlpha, float duration)
    {
        var startColor = m_Fade.color;
        var startAlpha = startColor.a;
        var time = 0f;
        while (time < duration)
        {
            time += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, time / duration);
            var rgb = Color.Lerp(startColor, color, t);
            SetFade(rgb, Mathf.Lerp(startAlpha, targetAlpha, t));
            yield return null;
        }

        SetFade(color, targetAlpha);
        m_FadeRoutine = null;
    }

    void SetFade(Color color, float alpha)
    {
        color.a = alpha;
        m_Fade.color = color;
        m_Fade.enabled = alpha > 0.001f;
    }

    static void SetAlpha(Image image, float alpha)
    {
        var color = image.color;
        color.a = alpha;
        image.color = color;
    }

    // ── 만들기 ──

    Canvas CreateCanvas(string name, Transform eye, float distance, int sortingOrder)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(eye, false);
        go.transform.localPosition = new Vector3(0f, 0f, distance);
        go.transform.localRotation = Quaternion.identity;
        // 1단위 = 1mm로 그려서 글자가 깔끔하게 나오게 한다
        go.transform.localScale = Vector3.one * 0.001f;

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = sortingOrder;
        var rect = (RectTransform)go.transform;
        var size = distance / k_CanvasDistance * k_CanvasSize * 1000f;
        rect.sizeDelta = new Vector2(size, size);
        return canvas;
    }

    Image CreateImage(Canvas canvas, string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(canvas.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.material = m_OverlayMaterial;
        image.raycastTarget = false;
        return image;
    }

    // 화면 전체를 덮는 그림 하나: 가운데 타원(가늘게 떴을 때 맑은 각도)은 투명하고 바깥으로 갈수록 진하다.
    // 가장자리 픽셀은 가장 진해서, 확대해 보여 줘도 그림 밖은 어둠이 이어진다 (UpdateSquint의 uvRect)
    RawImage CreateSquintVignette(Canvas canvas)
    {
        var go = new GameObject("SquintVignette", typeof(RectTransform));
        go.transform.SetParent(canvas.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        const int size = 256;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Squint" };
        // 그림 한 점이 시선에서 얼마나 떨어졌는지를 각도의 탄젠트로 잰다 (캔버스 반 폭 = halfTan)
        var halfTan = k_CanvasSize * 0.5f / k_CanvasDistance;
        var axisX = Mathf.Tan(m_SquintClearAngleH * Mathf.Deg2Rad);
        var axisY = Mathf.Tan(m_SquintClearAngleV * Mathf.Deg2Rad);
        var pixels = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var tx = ((x + 0.5f) / size * 2f - 1f) * halfTan / axisX;
                var ty = ((y + 0.5f) / size * 2f - 1f) * halfTan / axisY;
                var distance = Mathf.Sqrt(tx * tx + ty * ty);
                var a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, m_SquintSoftness, distance));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();

        var image = go.AddComponent<RawImage>();
        image.texture = texture;
        image.material = m_OverlayMaterial;
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    TMP_Text CreateText(Canvas canvas)
    {
        var go = new GameObject("Result", typeof(RectTransform));
        go.transform.SetParent(canvas.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var text = go.AddComponent<TextMeshProUGUI>();
        var subtitleText = m_Subtitle != null ? m_Subtitle.GetComponentInChildren<TMP_Text>(true) : null;
        if (subtitleText != null)
        {
            text.font = subtitleText.font;
            // 자막 글자 재질은 깊이 검사를 끈 것이라 벽에 가려지지 않는다
            text.fontSharedMaterial = subtitleText.fontSharedMaterial;
        }
        text.fontSize = 220f;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        return text;
    }

    // 가운데는 투명하고 가장자리로 갈수록 진해지는 원형 그림
    Sprite CreateVignetteSprite()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Vignette" };
        var pixels = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = (x + 0.5f) / size * 2f - 1f;
                var dy = (y + 0.5f) / size * 2f - 1f;
                // 그림의 한 점이 시선에서 몇 도 떨어져 있는지로 진하기를 정한다
                var distance = Mathf.Sqrt(dx * dx + dy * dy) * k_CanvasSize * 0.5f;
                var angle = Mathf.Atan2(distance, k_CanvasDistance) * Mathf.Rad2Deg;
                var a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(m_ClearAngle, m_FullAngle, angle));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
