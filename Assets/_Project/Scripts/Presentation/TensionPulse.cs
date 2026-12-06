using UnityEngine;

/// <summary>
/// 사수 턴의 고조음. 낮은 두 음이 번갈아 울린다.
/// - 총 지급·사수 턴 동안은 일정한 박자로 조용히 반복한다.
/// - 방아쇠를 당기면(<c>hammer_cock</c>) 바로 멎고 발사까지 울리지 않는다 (<see cref="m_StopOnTrigger"/>).
///   끄면 공이치기 시간(<see cref="TuningConfig.HammerDelay"/>) 동안 점점 빨라지고 커지다가, 발사 순간에 끝난다.
/// 음은 오디오 시계(dspTime)에 미리 예약해서 재생하므로 프레임이 흔들려도 박자가 밀리지 않는다.
/// 이벤트와 상태는 네트워크로 전달되므로 양쪽 기기 모두 듣는다.
/// </summary>
public class TensionPulse : MonoBehaviour
{
    [SerializeField] GameFlowController m_Flow;
    [SerializeField, Tooltip("공이치기 시간(Hammer Delay)을 읽는다")] TuningConfig m_Config;
    [SerializeField, Tooltip("낮은 음 (Audio/TensionLow)")] AudioClip m_LowNote;
    [SerializeField, Tooltip("높은 음 (Audio/TensionHigh)")] AudioClip m_HighNote;

    [Header("평소 (사수 턴)")]
    [SerializeField, Min(0.05f), Tooltip("평소 한 음 간격(초)")] float m_IdleInterval = 0.75f;
    [SerializeField, Range(0f, 1f), Tooltip("평소 음량")] float m_IdleVolume = 0.35f;

    [Header("방아쇠를 당긴 뒤")]
    [SerializeField, Tooltip("체크하면 방아쇠를 당긴 순간 멎는다 (정적). 끄면 아래 값대로 점점 빨라진다")] bool m_StopOnTrigger = true;
    [SerializeField, Min(0.03f), Tooltip("방아쇠를 당긴 순간 한 음 간격(초). 여기서부터 빨라진다")] float m_AccelStartInterval = 0.4f;
    [SerializeField, Min(0.03f), Tooltip("발사 직전 한 음 간격(초)")] float m_FinalInterval = 0.08f;
    [SerializeField, Range(0f, 2f), Tooltip("방아쇠를 당긴 순간 음량. 평소보다 확 커진다")] float m_AccelStartVolume = 0.9f;
    [SerializeField, Range(0f, 2f), Tooltip("발사 직전 음량. 1을 넘는 만큼은 같은 음을 하나 더 겹쳐 울린다")] float m_FinalVolume = 1.25f;
    [SerializeField, Tooltip("발사 직전 음 높이 배율 (1 = 그대로)")] float m_FinalPitch = 1.12f;
    [SerializeField, Min(0.1f), Tooltip("빨라지는 모양. 1이면 일정하게, 클수록 끝에 가서 몰아친다")] float m_AccelCurve = 1f;
    [SerializeField, Min(0f), Tooltip("발사 뒤에도 사수 턴이 이어지면 (공포탄으로 한 번 더 쏘기) 평소 박자로 돌아가기까지 쉬는 시간(초)")] float m_ResumeDelay = 1.5f;

    const double k_LookAhead = 0.12;

    AudioSource[] m_Sources;
    int m_SourceIndex;
    bool m_Active;
    bool m_HighNext;
    double m_NextNote = -1;
    double m_AccelStart = -1;
    double m_AccelEnd = -1;
    // 마지막으로 예약한 음 (방아쇠를 당긴 순간 아직 시작 안 했으면 취소한다)
    AudioSource m_LastSource;
    AudioSource m_LastExtra;
    double m_LastTime = -1;

    void Start()
    {
        // 앞 음의 꼬리가 울리는 동안 다음 음을 예약해야 해서 여러 개를 돌려 쓴다
        // 크게 울릴 때는 한 음에 두 개를 쓴다
        m_Sources = new AudioSource[16];
        for (var i = 0; i < m_Sources.Length; i++)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            // 사격 실눈의 먹먹함(듣는 쪽 필터)을 받지 않는다
            source.bypassListenerEffects = true;
            m_Sources[i] = source;
        }

        GameEvents.Raised += OnEvent;
    }

    void OnDestroy() => GameEvents.Raised -= OnEvent;

    void OnEvent(GameEvent gameEvent)
    {
        if (gameEvent.Name != "hammer_cock")
            return;

        var duration = m_Config != null ? m_Config.HammerDelay : 0f;
        if (duration <= 0f)
            return;
        // 아직 시작 안 한 평소 음은 취소한다. 멎는 방식이면 발사까지 새 음을 예약하지 않고, 빨라지는 방식이면 첫 음을 바로 울린다 (두 음이 겹쳐 들리지 않게)
        var now = AudioSettings.dspTime;
        if (m_LastSource != null && m_LastTime > now)
        {
            m_LastSource.Stop();
            if (m_LastExtra != null)
                m_LastExtra.Stop();
            m_HighNext = !m_HighNext;
        }
        m_AccelStart = now;
        m_AccelEnd = now + duration;
        m_NextNote = now + 0.02;
    }

    void Update()
    {
        var state = m_Flow != null ? m_Flow.StateMachine.Current : GameState.Lobby;
        var shooterPhase = state == GameState.GunHandover || state == GameState.ShooterTurn;
        var now = AudioSettings.dspTime;
        var accelerating = m_AccelEnd > now;

        if (!shooterPhase && !accelerating)
        {
            // 턴이 끝나면 새 음을 예약하지 않는다 (울리던 음은 꼬리까지 울린다)
            m_Active = false;
            m_AccelStart = m_AccelEnd = -1;
            return;
        }

        // 발사가 끝났는데 아직 사수 턴이면 (자신을 쐈는데 공포탄이라 한 번 더 쏜다) 잠깐 쉬었다가 평소 박자로 돌아간다
        if (m_AccelEnd > 0 && now >= m_AccelEnd)
        {
            m_AccelStart = m_AccelEnd = -1;
            m_NextNote = now + m_ResumeDelay;
        }

        if (!m_Active)
        {
            m_Active = true;
            m_HighNext = false;
            m_NextNote = now + 0.05;
        }

        while (m_NextNote < now + k_LookAhead)
        {
            // 멎는 방식: 방아쇠를 당긴 뒤 발사까지는 울리지 않는다
            if (m_StopOnTrigger && m_AccelEnd > 0)
                break;
            // 방아쇠를 당겼으면 공이치기 시간이 끝나는 순간(발사)까지만 울린다
            if (m_AccelEnd > 0 && m_NextNote >= m_AccelEnd)
                break;

            var progress = m_AccelEnd > 0 ? Mathf.Clamp01((float)((m_NextNote - m_AccelStart) / (m_AccelEnd - m_AccelStart))) : 0f;
            var shaped = Mathf.Pow(progress, m_AccelCurve);
            var volume = m_AccelEnd > 0 ? Mathf.Lerp(m_AccelStartVolume, m_FinalVolume, progress) : m_IdleVolume;
            Schedule(m_NextNote, volume, Mathf.Lerp(1f, m_FinalPitch, shaped));
            m_NextNote += m_AccelEnd > 0 ? Mathf.Lerp(m_AccelStartInterval, m_FinalInterval, shaped) : m_IdleInterval;
        }
    }

    void Schedule(double time, float volume, float pitch)
    {
        var clip = m_HighNext ? m_HighNote : m_LowNote;
        m_HighNext = !m_HighNext;
        if (clip == null)
            return;

        // AudioSource 음량은 1까지라, 넘는 만큼은 같은 음을 같은 시각에 하나 더 울려 키운다
        m_LastSource = Play(clip, time, Mathf.Min(volume, 1f), pitch);
        m_LastExtra = volume > 1f ? Play(clip, time, volume - 1f, pitch) : null;
        m_LastTime = time;
    }

    AudioSource Play(AudioClip clip, double time, float volume, float pitch)
    {
        var source = m_Sources[m_SourceIndex];
        m_SourceIndex = (m_SourceIndex + 1) % m_Sources.Length;
        source.Stop();
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.PlayScheduled(time);
        return source;
    }
}
