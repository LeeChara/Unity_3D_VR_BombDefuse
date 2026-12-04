using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 목소리 녹음에 낡은 라디오 같은 부드러운 '쉬—' 잡음을 섞은 사본을 만든다. 말하는 동안만 서서히 커졌다가, 말이 끊기면 서서히 사라진다.
/// 잡음은 높고 날카로운 쪽과 낮은 쪽을 깎아 가운데 대역(대략 300~2500Hz)만 남긴다.
/// 재생 중에 오디오 스레드에서 섞지 않고 처음 재생할 때 한 번 만들어 둔다
/// (오디오 스레드에서 C# 코드가 돌면 메모리 정리(GC) 때 함께 멈춰서 소리가 '세세세' 하고 반복된다).
/// </summary>
public static class VoiceNoise
{
    // 목소리 크기를 따라가는 속도(초). 짧으면 파형마다 잡음이 떨려 비닐 소리처럼 거칠어진다
    const float k_AttackTime = 0.03f;
    const float k_ReleaseTime = 0.25f;
    const float k_HighPassHz = 300f;
    const float k_LowPassHz = 2500f;

    static readonly Dictionary<AudioClip, (float noise, AudioClip clip)> s_Cache = new();

    /// <summary>잡음을 섞은 사본. 잡음이 0이거나 녹음을 읽을 수 없으면 원래 녹음을 돌려준다.</summary>
    /// <param name="noise">잡음 크기 (0~1)</param>
    public static AudioClip Apply(AudioClip source, float noise)
    {
        if (source == null || noise <= 0.001f)
            return source;
        if (s_Cache.TryGetValue(source, out var cached) && cached.clip != null && Mathf.Approximately(cached.noise, noise))
            return cached.clip;
        if (cached.clip != null)
        {
            if (Application.isPlaying)
                Object.Destroy(cached.clip);
            else
                Object.DestroyImmediate(cached.clip);
        }

        if (source.loadState != AudioDataLoadState.Loaded && !source.LoadAudioData())
            return source;
        var channels = source.channels;
        var data = new float[source.samples * channels];
        if (!source.GetData(data, 0))
            return source;

        Mix(data, channels, source.frequency, noise, source.name.GetHashCode());
        var clip = AudioClip.Create(source.name + "_noise", source.samples, channels, source.frequency, false);
        clip.SetData(data, 0);
        s_Cache[source] = (noise, clip);
        return clip;
    }

    static void Mix(float[] data, int channels, int rate, float noise, int seed)
    {
        var attack = 1f - Mathf.Exp(-1f / (k_AttackTime * rate));
        var release = 1f - Mathf.Exp(-1f / (k_ReleaseTime * rate));
        var highPass = 1f - Mathf.Exp(-2f * Mathf.PI * k_HighPassHz / rate);
        var lowPass = 1f - Mathf.Exp(-2f * Mathf.PI * k_LowPassHz / rate);
        var random = new System.Random(seed);
        float envelope = 0f, highState = 0f, low1 = 0f, low2 = 0f, p0 = 0f, p1 = 0f, p2 = 0f;

        for (var i = 0; i < data.Length; i += channels)
        {
            // 목소리 크기: 천천히 오르고 더 천천히 내려간다
            var level = Mathf.Abs(data[i]);
            envelope += (level - envelope) * (level > envelope ? attack : release);
            var gate = Mathf.Clamp01(envelope * 8f);
            gate *= gate * (3f - 2f * gate);

            // 분홍 잡음 (높은 소리가 덜한 잡음)
            var white = (float)(random.NextDouble() * 2.0 - 1.0);
            p0 = 0.99765f * p0 + white * 0.0990460f;
            p1 = 0.96300f * p1 + white * 0.2965164f;
            p2 = 0.57000f * p2 + white * 1.0526913f;
            var pink = (p0 + p1 + p2 + white * 0.1848f) * 0.2f;

            // 낮은 웅웅 소리를 빼고 (고역 통과), 높은 치찰음을 두 번 깎는다 (저역 통과)
            highState += (pink - highState) * highPass;
            var band = pink - highState;
            low1 += (band - low1) * lowPass;
            low2 += (low1 - low2) * lowPass;

            var sample = low2 * noise * 0.25f * gate;
            for (var c = 0; c < channels; c++)
                data[i + c] += sample;
        }
    }
}
