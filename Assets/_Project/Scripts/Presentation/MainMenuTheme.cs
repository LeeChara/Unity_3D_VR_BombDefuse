using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// 메인 메뉴 판(LanSessionPanel)을 방 코드 키보드(<see cref="RoomCodeKeyboard"/>)와 같은 진행자 테마로 꾸민다.
/// 어두운 나무판에 놋쇠 테두리와 못, 쇠 버튼에 놋쇠 테, 상아색 글자, 붉게 빛나는 제목 줄. 시작 버튼은 붉은 키다.
/// 방을 만들면 제목 아래에 방 코드가 키보드의 코드 칸처럼 크게 빛난다. 버튼은 가리키면 따뜻하게 빛난다.
/// 씬의 판 구성(이름·위치)은 그대로 두고 Play 때 재질과 장식만 바꾼다. 에셋은 쓰지 않는다.
/// </summary>
[DefaultExecutionOrder(-10)]
public class MainMenuTheme : MonoBehaviour
{
    static readonly Color k_WoodColor = new Color(0.2f, 0.12f, 0.08f);
    static readonly Color k_BrassColor = new Color(0.62f, 0.45f, 0.2f);
    static readonly Color k_KeyColor = new Color(0.16f, 0.16f, 0.17f);
    static readonly Color k_KeyRimColor = new Color(0.45f, 0.35f, 0.18f);
    static readonly Color k_SlotColor = new Color(0.05f, 0.035f, 0.03f);
    static readonly Color k_IvoryColor = new Color(0.93f, 0.88f, 0.76f);
    static readonly Color k_IvoryDim = new Color(0.93f, 0.88f, 0.76f, 0.8f);
    static readonly Color k_RedColor = new Color(0.88f, 0.24f, 0.2f);
    static readonly Color k_RedGlow = new Color(1f, 0.16f, 0.1f);
    static readonly Color k_HoverGlow = new Color(0.8f, 0.5f, 0.25f) * 0.1f;

    static MainMenuTheme s_Instance;

    readonly List<TextMeshPro> m_CodeTexts = new List<TextMeshPro>();
    readonly List<Material> m_CodeGlows = new List<Material>();
    readonly List<GameObject> m_CodeParts = new List<GameObject>();
    Material m_TitleLine;
    Material m_StartMaterial;
    string m_ShownCode = "";

    /// <summary>테마가 켜져 있어서 방 코드를 따로 크게 보여 주는 중인지. 상태 문구에서는 코드 줄을 뺀다.</summary>
    public static bool ShowsRoomCode => s_Instance != null;

    void Awake()
    {
        s_Instance = this;
        // 판 치수는 Board에서 읽는다
        var board = transform.Find("Board");
        var width = board != null ? board.localScale.x : 0.9f;
        var height = board != null ? board.localScale.y : 0.95f;
        var front = board != null ? board.localPosition.z - board.localScale.z * 0.5f : 0.02f;

        if (board != null)
            board.GetComponent<MeshRenderer>().sharedMaterial = RoomCodeKeyboard.MakeLit(k_WoodColor, 0f, 0.35f);

        DecorateFrame(width, height, front);
        StyleTexts();
        StyleButtons(front);
        CreateCodeDisplay(front);
    }

    void OnDestroy()
    {
        if (s_Instance == this)
            s_Instance = null;
    }

    // 놋쇠 테두리 네 변과 귀퉁이 못
    void DecorateFrame(float width, float height, float front)
    {
        const float frame = 0.012f;
        var top = height * 0.5f;
        var z = front - 0.004f;
        var frameMaterial = RoomCodeKeyboard.MakeLit(k_BrassColor, 0.85f, 0.65f);
        CreateBox("Frame_Top", new Vector3(0f, top - frame * 0.5f, z), new Vector3(width, frame, 0.008f), frameMaterial);
        CreateBox("Frame_Bottom", new Vector3(0f, -top + frame * 0.5f, z), new Vector3(width, frame, 0.008f), frameMaterial);
        CreateBox("Frame_Left", new Vector3(-width * 0.5f + frame * 0.5f, 0f, z), new Vector3(frame, height, 0.008f), frameMaterial);
        CreateBox("Frame_Right", new Vector3(width * 0.5f - frame * 0.5f, 0f, z), new Vector3(frame, height, 0.008f), frameMaterial);

        var nailMaterial = RoomCodeKeyboard.MakeLit(k_BrassColor * 0.8f, 0.9f, 0.7f);
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sy in new[] { -1f, 1f })
                CreateCylinder("Nail", new Vector3(sx * (width * 0.5f - 0.028f), sy * (top - 0.028f), z - 0.004f), 0.012f, 0.006f, nailMaterial);
    }

    // 제목은 붉게, 아래에 빛나는 줄. 나머지 글자는 상아색 굵게
    void StyleTexts()
    {
        foreach (var text in GetComponentsInChildren<TextMeshPro>(true))
        {
            text.fontStyle = FontStyles.Bold;
            if (text.name == "Title")
            {
                text.color = k_RedColor;
                text.characterSpacing = 6f;
            }
            else if (text.name == "Status" || text.name == "Volume")
            {
                text.color = k_IvoryDim;
            }
            else
            {
                text.color = k_IvoryColor;
            }
        }

        var title = transform.Find("Title");
        if (title != null)
        {
            m_TitleLine = RoomCodeKeyboard.MakeLit(k_RedColor * 0.3f, 0f, 0.3f, k_RedGlow * 1.2f);
            var titleText = title.GetComponent<TextMeshPro>();
            var lineY = title.localPosition.y - titleText.rectTransform.sizeDelta.y * 0.5f + 0.01f;
            CreateBox("TitleLine", new Vector3(0f, lineY, -0.003f), new Vector3(0.34f, 0.003f, 0.004f), m_TitleLine);
        }

        // 상태 문구는 코드 칸 아래로 조금 내려 두 줄이 들어가게 한다
        var status = transform.Find("Status");
        if (status != null)
        {
            status.localPosition = new Vector3(0f, 0.125f, status.localPosition.z);
            status.GetComponent<TextMeshPro>().rectTransform.sizeDelta = new Vector2(0.8f, 0.1f);
        }
    }

    // 버튼은 쇠 키 + 놋쇠 테. 시작 버튼은 붉은 키. 가리키면 따뜻하게 빛난다
    void StyleButtons(float front)
    {
        foreach (var button in GetComponentsInChildren<LanSessionButton>(true))
        {
            var isStart = button.name == "Button_START";
            var material = RoomCodeKeyboard.MakeLit(isStart ? new Color(0.45f, 0.1f, 0.08f) : k_KeyColor, isStart ? 0.3f : 0.6f, 0.55f, Color.black);
            if (isStart)
                m_StartMaterial = material;
            button.GetComponent<MeshRenderer>().sharedMaterial = material;

            var scale = button.transform.localScale;
            var position = button.transform.localPosition;
            CreateBox("Rim_" + button.name, new Vector3(position.x, position.y, front - 0.003f), new Vector3(scale.x + 0.012f, scale.y + 0.012f, 0.006f), RoomCodeKeyboard.MakeLit(k_KeyRimColor, 0.8f, 0.6f));

            var feel = button.gameObject.AddComponent<HoverGlow>();
            feel.Material = material;
            feel.Glow = k_HoverGlow;
        }
    }

    // 제목 아래 방 코드 칸 네 개. 방에 있을 때만 보인다
    void CreateCodeDisplay(float front)
    {
        const float slotStep = 0.095f;
        const float slotY = 0.225f;
        var slotMaterial = RoomCodeKeyboard.MakeLit(k_SlotColor, 0.2f, 0.5f);
        for (var i = 0; i < LanSession.RoomCodeLength; i++)
        {
            var x = (i - (LanSession.RoomCodeLength - 1) * 0.5f) * slotStep;
            m_CodeParts.Add(CreateBox($"Slot_{i}", new Vector3(x, slotY, front - 0.004f), new Vector3(0.078f, 0.09f, 0.008f), slotMaterial));
            var glow = RoomCodeKeyboard.MakeLit(k_RedColor * 0.4f, 0f, 0.3f, k_RedGlow);
            m_CodeParts.Add(CreateBox($"SlotLine_{i}", new Vector3(x, slotY - 0.04f, front - 0.009f), new Vector3(0.06f, 0.004f, 0.004f), glow));
            m_CodeGlows.Add(glow);

            var text = new GameObject($"SlotText_{i}").AddComponent<TextMeshPro>();
            text.transform.SetParent(transform, false);
            text.transform.localPosition = new Vector3(x, slotY + 0.003f, front - 0.01f);
            text.rectTransform.sizeDelta = new Vector2(0.078f, 0.08f);
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 0.05f;
            text.fontSizeMax = 0.9f;
            text.fontStyle = FontStyles.Bold;
            text.color = k_IvoryColor;
            m_CodeTexts.Add(text);
            m_CodeParts.Add(text.gameObject);
        }
        SetCodeShown(false);
    }

    void Update()
    {
        var session = LanSession.Instance;
        var code = session != null ? session.RoomCode : "";
        if (code != m_ShownCode)
        {
            m_ShownCode = code;
            SetCodeShown(code.Length > 0);
            for (var i = 0; i < m_CodeTexts.Count; i++)
                m_CodeTexts[i].text = i < code.Length ? code[i].ToString() : "";
        }

        // 코드 칸 밑줄과 제목 줄은 천천히 숨 쉬듯 빛난다
        var breath = 1.1f + 0.4f * Mathf.Sin(Time.unscaledTime * 1.5f);
        foreach (var glow in m_CodeGlows)
            glow.SetColor("_EmissionColor", k_RedGlow * breath);
        if (m_TitleLine != null)
            m_TitleLine.SetColor("_EmissionColor", k_RedGlow * (0.9f + 0.3f * Mathf.Sin(Time.unscaledTime * 0.8f)));

        // 시작할 수 있으면 시작 버튼이 맥동한다
        if (m_StartMaterial != null)
        {
            var canStart = session != null && session.CanStartGame;
            var pulse = canStart ? 0.6f + 0.6f * Mathf.Sin(Time.unscaledTime * 4f) : 0f;
            m_StartMaterial.SetColor("_EmissionColor", k_RedGlow * Mathf.Max(0f, pulse));
        }
    }

    void SetCodeShown(bool shown)
    {
        foreach (var part in m_CodeParts)
            part.SetActive(shown);
    }

    GameObject CreateBox(string name, Vector3 localPosition, Vector3 size, Material material)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(transform, false);
        box.transform.localPosition = localPosition;
        box.transform.localScale = size;
        box.GetComponent<MeshRenderer>().sharedMaterial = material;
        return box;
    }

    GameObject CreateCylinder(string name, Vector3 localPosition, float diameter, float thickness, Material material)
    {
        var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cylinder.name = name;
        Destroy(cylinder.GetComponent<Collider>());
        cylinder.transform.SetParent(transform, false);
        cylinder.transform.localPosition = localPosition;
        cylinder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        cylinder.transform.localScale = new Vector3(diameter, thickness * 0.5f, diameter);
        cylinder.GetComponent<MeshRenderer>().sharedMaterial = material;
        return cylinder;
    }

    /// <summary>손(레이)이 가리키는 동안 버튼이 따뜻하게 빛난다. 시작 버튼의 맥동은 테마가 따로 그린다.</summary>
    class HoverGlow : MonoBehaviour
    {
        public Material Material;
        public Color Glow;

        XRBaseInteractable m_Interactable;
        bool m_On;

        void Awake() => m_Interactable = GetComponent<XRBaseInteractable>();

        void OnEnable()
        {
            m_Interactable.hoverEntered.AddListener(Refresh);
            m_Interactable.hoverExited.AddListener(Refresh);
        }

        void OnDisable()
        {
            m_Interactable.hoverEntered.RemoveListener(Refresh);
            m_Interactable.hoverExited.RemoveListener(Refresh);
            Set(false);
        }

        void Refresh(BaseInteractionEventArgs args) => Set(m_Interactable.isHovered);

        void Set(bool on)
        {
            if (on == m_On || Material == null || name == "Button_START")
                return;
            m_On = on;
            Material.SetColor("_EmissionColor", on ? Glow : Color.black);
        }
    }
}
