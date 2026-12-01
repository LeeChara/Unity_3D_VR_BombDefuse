using System;
using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// 방 코드를 치는 가상 키보드. 참가하기를 누르면 플레이어 눈앞에 뜨고, 영문·숫자 키를 손(레이)으로 가리켜 트리거로 누른다.
/// 코드가 다 차면 참가 키를 눌러 <see cref="LanSession.Join(string)"/>을 부른다. 취소를 누르거나 방에 들어가면 사라진다.
/// 생김새는 진행자의 낡은 타자기: 어두운 나무판에 놋쇠 테두리, 둥근 쇠 키캡, 붉게 빛나는 코드 칸. 에셋 없이 프리미티브와 머티리얼로 만든다.
/// 씬에 미리 두지 않고 처음 쓸 때 코드로 만든다. 기기마다 하나뿐이며 네트워크 오브젝트가 아니다.
/// </summary>
public class RoomCodeKeyboard : MonoBehaviour
{
    // 키캡 지름과 간격(m)
    const float k_KeySize = 0.062f;
    const float k_KeyStep = 0.075f;
    const float k_KeyHeight = 0.018f;
    const float k_OpenDuration = 0.25f;

    static readonly string[] k_Rows = { "1234567890", "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };

    // 색: 어두운 나무, 놋쇠, 쇠 키캡, 상아색 글자, 진행자 빨강
    static readonly Color k_WoodColor = new Color(0.2f, 0.12f, 0.08f);
    static readonly Color k_BrassColor = new Color(0.62f, 0.45f, 0.2f);
    static readonly Color k_KeyColor = new Color(0.16f, 0.16f, 0.17f);
    static readonly Color k_KeyRimColor = new Color(0.45f, 0.35f, 0.18f);
    static readonly Color k_SlotColor = new Color(0.05f, 0.035f, 0.03f);
    static readonly Color k_IvoryColor = new Color(0.93f, 0.88f, 0.76f);
    static readonly Color k_RedColor = new Color(0.88f, 0.24f, 0.2f);
    static readonly Color k_RedGlow = new Color(1f, 0.16f, 0.1f);

    static RoomCodeKeyboard s_Instance;

    readonly List<RoomCodeKey> m_Keys = new List<RoomCodeKey>();
    readonly List<TextMeshPro> m_SlotTexts = new List<TextMeshPro>();
    readonly List<Material> m_SlotGlows = new List<Material>();
    readonly List<float> m_SlotPopTimes = new List<float>();
    Material m_SubmitMaterial;
    Material m_TitleGlowMaterial;
    AudioSource m_Audio;
    AudioClip m_ClickClip;
    AudioClip m_SubmitClip;
    string m_Code = "";
    Action<string> m_OnSubmit;
    float m_OpenTime;
    Vector3 m_FullScale = Vector3.one;

    /// <summary>지금 보이는 중인지.</summary>
    public static bool IsShown => s_Instance != null && s_Instance.gameObject.activeSelf;

    /// <summary>지금까지 친 코드.</summary>
    public string Code => m_Code;

    public bool IsFull => m_Code.Length >= LanSession.RoomCodeLength;

    /// <summary>플레이어 눈앞에 키보드를 띄운다. 참가 키를 누르면 <paramref name="onSubmit"/>에 코드를 넘긴다.</summary>
    public static void Show(Action<string> onSubmit)
    {
        if (s_Instance == null)
            s_Instance = Build();

        s_Instance.m_OnSubmit = onSubmit;
        s_Instance.m_Code = "";
        s_Instance.RefreshSlots();
        s_Instance.PlaceInFrontOfPlayer();
        s_Instance.m_OpenTime = Time.unscaledTime;
        s_Instance.transform.localScale = s_Instance.m_FullScale * 0.6f;
        s_Instance.gameObject.SetActive(true);
    }

    public static void Hide()
    {
        if (s_Instance != null)
            s_Instance.gameObject.SetActive(false);
    }

    /// <summary>키가 눌렸다.</summary>
    public void Press(RoomCodeKey.Kind kind, string value)
    {
        switch (kind)
        {
            case RoomCodeKey.Kind.Character:
                if (!IsFull)
                {
                    m_Code += value;
                    m_SlotPopTimes[m_Code.Length - 1] = Time.unscaledTime;
                }
                PlayClick(false);
                break;
            case RoomCodeKey.Kind.Backspace:
                if (m_Code.Length > 0)
                    m_Code = m_Code.Substring(0, m_Code.Length - 1);
                PlayClick(false);
                break;
            case RoomCodeKey.Kind.Submit:
                if (IsFull)
                {
                    PlayClick(true);
                    var code = m_Code;
                    Hide();
                    m_OnSubmit?.Invoke(code);
                }
                return;
            case RoomCodeKey.Kind.Cancel:
                PlayClick(false);
                Hide();
                return;
        }

        RefreshSlots();
    }

    void Update()
    {
        // 키보드가 열린 채로 방을 만들거나 들어갔으면 더 필요 없다
        var session = LanSession.Instance;
        if (session != null && session.IsActive)
        {
            Hide();
            return;
        }

        // 열릴 때 작았다가 튀어나오듯 커진다
        var open = Mathf.Clamp01((Time.unscaledTime - m_OpenTime) / k_OpenDuration);
        var eased = 1f - (1f - open) * (1f - open);
        transform.localScale = m_FullScale * Mathf.Lerp(0.6f, 1f, eased);

        AnimateSlots();

        // 코드가 다 차면 참가 키가 천천히 붉게 맥동한다
        if (m_SubmitMaterial != null)
        {
            var pulse = IsFull ? 0.6f + 0.6f * Mathf.Sin(Time.unscaledTime * 4f) : 0f;
            m_SubmitMaterial.SetColor("_EmissionColor", k_RedGlow * Mathf.Max(0f, pulse));
        }
    }

    // 코드 칸: 친 글자는 상아색으로 크게, 다음 칸은 붉은 밑줄이 깜빡이고, 방금 친 글자는 잠깐 커졌다 돌아온다
    void AnimateSlots()
    {
        for (var i = 0; i < m_SlotTexts.Count; i++)
        {
            var filled = i < m_Code.Length;
            var isCursor = i == m_Code.Length;
            var glow = filled ? 1.4f : isCursor ? 0.4f + 1.2f * Mathf.Max(0f, Mathf.Sin(Time.unscaledTime * 3f)) : 0.08f;
            m_SlotGlows[i].SetColor("_EmissionColor", k_RedGlow * glow);

            var sincePop = Time.unscaledTime - m_SlotPopTimes[i];
            var pop = filled && sincePop < 0.18f ? 1f + 0.5f * Mathf.Sin(sincePop / 0.18f * Mathf.PI) : 1f;
            m_SlotTexts[i].transform.localScale = Vector3.one * pop;
        }
    }

    void RefreshSlots()
    {
        for (var i = 0; i < m_SlotTexts.Count; i++)
            m_SlotTexts[i].text = i < m_Code.Length ? m_Code[i].ToString() : "";
    }

    // 머리 앞 조금 아래에, 판이 눈을 올려다보도록 기울여 둔다
    void PlaceInFrontOfPlayer()
    {
        var origin = FindAnyObjectByType<XROrigin>();
        var camera = origin != null && origin.Camera != null ? origin.Camera.transform : (Camera.main != null ? Camera.main.transform : null);
        if (camera == null)
            return;

        var forward = Vector3.ProjectOnPlane(camera.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        var eye = camera.position;
        var center = eye + forward * 0.7f + Vector3.down * 0.2f;
        // 앞면(-Z)이 눈을 본다
        transform.SetPositionAndRotation(center, Quaternion.LookRotation(center - eye, Vector3.up));
    }

    void PlayClick(bool submit)
    {
        if (m_Audio == null)
            return;
        m_Audio.pitch = submit ? 0.8f : UnityEngine.Random.Range(0.95f, 1.08f);
        m_Audio.PlayOneShot(submit ? m_SubmitClip : m_ClickClip, submit ? 0.9f : 0.6f);
    }

    // ── 만들기 ──

    static RoomCodeKeyboard Build()
    {
        var root = new GameObject("RoomCodeKeyboard");
        var keyboard = root.AddComponent<RoomCodeKeyboard>();

        var columns = k_Rows[0].Length;
        var width = columns * k_KeyStep + 0.06f;
        // 위에서부터: 제목, 코드 칸, 글자 줄 네 개, 아래 줄(취소·참가)
        var rowCount = k_Rows.Length + 1;
        var keysHeight = rowCount * k_KeyStep;
        var height = keysHeight + 0.29f;
        var top = height * 0.5f;

        // 나무판과 놋쇠 테두리
        var board = CreateBox(root.transform, "Board", new Vector3(0f, 0f, 0.012f), new Vector3(width, height, 0.024f), MakeLit(k_WoodColor, 0f, 0.35f));
        var frame = 0.012f;
        var frameMaterial = MakeLit(k_BrassColor, 0.85f, 0.65f);
        CreateBox(root.transform, "Frame_Top", new Vector3(0f, top - frame * 0.5f, -0.002f), new Vector3(width, frame, 0.008f), frameMaterial);
        CreateBox(root.transform, "Frame_Bottom", new Vector3(0f, -top + frame * 0.5f, -0.002f), new Vector3(width, frame, 0.008f), frameMaterial);
        CreateBox(root.transform, "Frame_Left", new Vector3(-width * 0.5f + frame * 0.5f, 0f, -0.002f), new Vector3(frame, height, 0.008f), frameMaterial);
        CreateBox(root.transform, "Frame_Right", new Vector3(width * 0.5f - frame * 0.5f, 0f, -0.002f), new Vector3(frame, height, 0.008f), frameMaterial);
        // 네 귀퉁이 못
        var nailMaterial = MakeLit(k_BrassColor * 0.8f, 0.9f, 0.7f);
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sy in new[] { -1f, 1f })
                CreateCylinder(root.transform, "Nail", new Vector3(sx * (width * 0.5f - 0.028f), sy * (top - 0.028f), -0.006f), 0.012f, 0.006f, nailMaterial);

        // 제목과 그 아래 붉게 빛나는 줄
        var title = CreateText(root.transform, "Title", new Vector3(0f, top - 0.06f, -0.002f), new Vector2(width - 0.1f, 0.07f), "방 코드 입력", 0.5f, k_RedColor);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 6f;
        keyboard.m_TitleGlowMaterial = MakeLit(k_RedColor * 0.3f, 0f, 0.3f, k_RedGlow * 1.2f);
        CreateBox(root.transform, "TitleLine", new Vector3(0f, top - 0.1f, -0.003f), new Vector2(0.3f, 0.003f), keyboard.m_TitleGlowMaterial);

        // 코드 칸 네 개
        var slotStep = 0.11f;
        var slotY = top - 0.185f;
        var slotMaterial = MakeLit(k_SlotColor, 0.2f, 0.5f);
        for (var i = 0; i < LanSession.RoomCodeLength; i++)
        {
            var x = (i - (LanSession.RoomCodeLength - 1) * 0.5f) * slotStep;
            CreateBox(root.transform, $"Slot_{i}", new Vector3(x, slotY, -0.004f), new Vector3(0.09f, 0.115f, 0.008f), slotMaterial);
            var glow = MakeLit(k_RedColor * 0.4f, 0f, 0.3f, k_RedGlow);
            CreateBox(root.transform, $"SlotLine_{i}", new Vector3(x, slotY - 0.05f, -0.009f), new Vector2(0.07f, 0.004f), glow);
            keyboard.m_SlotGlows.Add(glow);
            var slotText = CreateText(root.transform, $"SlotText_{i}", new Vector3(x, slotY + 0.004f, -0.01f), new Vector2(0.09f, 0.1f), "", 1.1f, k_IvoryColor);
            slotText.fontStyle = FontStyles.Bold;
            keyboard.m_SlotTexts.Add(slotText);
            keyboard.m_SlotPopTimes.Add(-1f);
        }

        // 키 줄. 각 줄은 가운데 맞춤
        var firstRowY = top - 0.29f - k_KeyStep * 0.5f;
        for (var r = 0; r < k_Rows.Length; r++)
        {
            var row = k_Rows[r];
            var y = firstRowY - r * k_KeyStep;
            // 마지막 글자 줄 오른쪽에 지움 키를 붙이므로 그만큼 왼쪽으로 민다
            var extra = r == k_Rows.Length - 1 ? k_KeyStep * 1.5f : 0f;
            var startX = -(row.Length * k_KeyStep + extra) * 0.5f + k_KeyStep * 0.5f;
            for (var c = 0; c < row.Length; c++)
                keyboard.CreateRoundKey(row[c].ToString(), RoomCodeKey.Kind.Character, new Vector2(startX + c * k_KeyStep, y));

            if (r == k_Rows.Length - 1)
            {
                var backWidth = k_KeyStep * 1.5f + k_KeySize * 0.5f;
                var backX = startX + row.Length * k_KeyStep - k_KeyStep * 0.5f + backWidth * 0.5f;
                keyboard.CreateBarKey("지움", RoomCodeKey.Kind.Backspace, new Vector2(backX, y), backWidth, k_KeyColor, null);
            }
        }

        // 아래 줄: 취소(왼쪽), 참가(오른쪽, 붉은 키)
        var bottomY = firstRowY - k_Rows.Length * k_KeyStep;
        var wide = k_KeyStep * 3f - 0.01f;
        keyboard.CreateBarKey("취소", RoomCodeKey.Kind.Cancel, new Vector2(-wide * 0.5f - 0.06f, bottomY), wide, k_KeyColor, null);
        keyboard.m_SubmitMaterial = MakeLit(new Color(0.45f, 0.1f, 0.08f), 0.3f, 0.5f, Color.black);
        keyboard.CreateBarKey("참가", RoomCodeKey.Kind.Submit, new Vector2(wide * 0.5f + 0.06f, bottomY), wide, Color.clear, keyboard.m_SubmitMaterial);

        // 클릭음은 짧은 소음을 코드로 만든다 (에셋 없음)
        keyboard.m_Audio = root.AddComponent<AudioSource>();
        keyboard.m_Audio.spatialBlend = 1f;
        keyboard.m_Audio.playOnAwake = false;
        keyboard.m_ClickClip = MakeClick("KeyClick", 0.045f, 2600f);
        keyboard.m_SubmitClip = MakeClick("KeySubmit", 0.12f, 900f);

        root.SetActive(false);
        return keyboard;
    }

    // 둥근 타자기 키: 놋쇠 테 위에 쇠 키캡, 상아색 글자
    void CreateRoundKey(string label, RoomCodeKey.Kind kind, Vector2 position)
    {
        var rim = CreateCylinder(transform, $"KeyRim_{label}", new Vector3(position.x, position.y, -0.003f), k_KeySize + 0.008f, 0.006f, MakeLit(k_KeyRimColor, 0.8f, 0.6f));
        rim.GetComponent<Collider>().enabled = false;

        var keyMaterial = MakeLit(k_KeyColor, 0.6f, 0.55f, Color.black);
        var key = CreateCylinder(transform, $"Key_{label}", new Vector3(position.x, position.y, -k_KeyHeight * 0.5f - 0.004f), k_KeySize, k_KeyHeight, keyMaterial);
        FinishKey(key, label, kind, position, k_KeySize, keyMaterial, 0.55f);
    }

    // 넓은 막대 키 (지움·취소·참가)
    void CreateBarKey(string label, RoomCodeKey.Kind kind, Vector2 position, float width, Color color, Material material)
    {
        var keyMaterial = material != null ? material : MakeLit(color, 0.6f, 0.55f, Color.black);
        var key = CreateBox(transform, $"Key_{label}", new Vector3(position.x, position.y, -k_KeyHeight * 0.5f - 0.004f), new Vector3(width, k_KeySize * 0.9f, k_KeyHeight), keyMaterial);
        FinishKey(key, label, kind, position, width, keyMaterial, 0.3f);
    }

    void FinishKey(GameObject key, string label, RoomCodeKey.Kind kind, Vector2 position, float width, Material keyMaterial, float fontSize)
    {
        key.AddComponent<XRSimpleInteractable>();
        var text = CreateText(transform, $"Label_{label}", new Vector3(position.x, position.y, -k_KeyHeight - 0.0055f), new Vector2(width - 0.008f, k_KeySize - 0.012f), label, fontSize, k_IvoryColor);
        text.fontStyle = FontStyles.Bold;

        var keyComponent = key.AddComponent<RoomCodeKey>();
        keyComponent.Init(this, kind, label, keyMaterial, text, k_KeyHeight);
        m_Keys.Add(keyComponent);
    }

    static GameObject CreateBox(Transform parent, string name, Vector3 localPosition, Vector3 size, Material material)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPosition;
        box.transform.localScale = size;
        box.GetComponent<MeshRenderer>().sharedMaterial = material;
        return box;
    }

    static GameObject CreateBox(Transform parent, string name, Vector3 localPosition, Vector2 size, Material material)
    {
        var box = CreateBox(parent, name, localPosition, new Vector3(size.x, size.y, 0.004f), material);
        Destroy(box.GetComponent<Collider>());
        return box;
    }

    // 앞(-Z)을 보는 납작한 원기둥. 기본 원기둥은 Y축이 길이라 X로 90도 돌린다
    static GameObject CreateCylinder(Transform parent, string name, Vector3 localPosition, float diameter, float thickness, Material material)
    {
        var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cylinder.name = name;
        cylinder.transform.SetParent(parent, false);
        cylinder.transform.localPosition = localPosition;
        cylinder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        cylinder.transform.localScale = new Vector3(diameter, thickness * 0.5f, diameter);
        cylinder.GetComponent<MeshRenderer>().sharedMaterial = material;
        // 캡슐 콜라이더보다 상자가 레이에 잘 맞는다
        Destroy(cylinder.GetComponent<Collider>());
        cylinder.AddComponent<BoxCollider>();
        return cylinder;
    }

    static TextMeshPro CreateText(Transform parent, string name, Vector3 localPosition, Vector2 size, string text, float fontSize, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;

        var tmp = go.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = size;
        tmp.text = text;
        tmp.alignment = TextAlignmentOptions.Center;
        // 패널 글자와 같은 방식: 칸에 맞춰 자동으로 키운다. fontSize는 최대 크기
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 0.05f;
        tmp.fontSizeMax = fontSize;
        tmp.color = color;
        return tmp;
    }

    /// <summary>URP Lit 머티리얼. emission을 주면 Bloom으로 빛난다.</summary>
    public static Material MakeLit(Color color, float metallic, float smoothness, Color? emission = null)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.color = color;
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        if (emission.HasValue)
        {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor("_EmissionColor", emission.Value);
        }
        return material;
    }

    // 짧게 '딸깍' 하는 소리: 톤 하나에 잡음을 섞고 빠르게 줄인다
    static AudioClip MakeClick(string name, float seconds, float frequency)
    {
        const int rate = 44100;
        var samples = Mathf.CeilToInt(seconds * rate);
        var data = new float[samples];
        var random = new System.Random(7);
        for (var i = 0; i < samples; i++)
        {
            var t = (float)i / rate;
            var envelope = Mathf.Exp(-t / seconds * 6f);
            var tone = Mathf.Sin(2f * Mathf.PI * frequency * t) * 0.6f;
            var noise = ((float)random.NextDouble() * 2f - 1f) * 0.4f;
            data[i] = (tone + noise) * envelope;
        }
        var clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
