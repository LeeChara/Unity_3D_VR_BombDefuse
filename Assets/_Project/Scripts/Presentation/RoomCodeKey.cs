using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// 가상 키보드(<see cref="RoomCodeKeyboard"/>)의 키 하나. 손(레이)으로 가리키면 살짝 떠오르며 따뜻하게 빛나고,
/// 트리거를 누르면 키가 쑥 들어갔다 나오면서 키보드에 알린다.
/// 지금 누를 수 없는 키(코드가 다 찼을 때의 글자 키, 비었을 때의 지움 키, 덜 찼을 때의 참가 키)는 글자를 흐리게 한다.
/// </summary>
[RequireComponent(typeof(XRSimpleInteractable))]
public class RoomCodeKey : TriggerInteraction
{
    public enum Kind
    {
        Character,
        Backspace,
        Submit,
        Cancel,
    }

    static readonly Color k_HoverGlow = new Color(0.8f, 0.5f, 0.25f) * 0.18f;
    const float k_PressDuration = 0.1f;

    RoomCodeKeyboard m_Keyboard;
    Kind m_Kind;
    string m_Value;
    Material m_Material;
    TMP_Text m_Label;
    Color m_LabelColor;
    float m_Height;
    XRBaseInteractable m_Interactable;
    Vector3 m_RestPosition;
    Vector3 m_LabelRestPosition;
    float m_PressTime = -1f;
    bool m_Glowing;

    public void Init(RoomCodeKeyboard keyboard, Kind kind, string value, Material material, TMP_Text label, float height)
    {
        m_Keyboard = keyboard;
        m_Kind = kind;
        m_Value = value;
        m_Material = material;
        m_Label = label;
        m_LabelColor = label.color;
        m_Height = height;
        m_RestPosition = transform.localPosition;
        m_LabelRestPosition = label.transform.localPosition;
    }

    bool IsAvailable
    {
        get
        {
            if (m_Keyboard == null)
                return false;
            switch (m_Kind)
            {
                case Kind.Character:
                    return !m_Keyboard.IsFull;
                case Kind.Backspace:
                    return m_Keyboard.Code.Length > 0;
                case Kind.Submit:
                    return m_Keyboard.IsFull;
                default:
                    return true;
            }
        }
    }

    protected override void Awake()
    {
        base.Awake();
        m_Interactable = GetComponent<XRBaseInteractable>();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        SetGlow(false);
        m_PressTime = -1f;
        if (m_Keyboard != null)
            ApplyOffset(0f);
    }

    protected override void Update()
    {
        base.Update();
        if (m_Keyboard == null)
            return;

        var available = IsAvailable;
        var hovered = m_Interactable != null && m_Interactable.isHovered && available;

        if (m_Label != null)
        {
            var color = m_LabelColor;
            color.a = available ? 1f : 0.3f;
            m_Label.color = color;
        }
        // 참가 키는 키보드가 맥동을 그리므로 여기서 빛을 건드리지 않는다
        if (m_Kind != Kind.Submit)
            SetGlow(hovered);

        // 누르면 키 높이의 60%만큼 들어갔다 돌아온다. 가리키는 동안은 2mm 떠오른다
        var sincePress = Time.unscaledTime - m_PressTime;
        float offset;
        if (m_PressTime >= 0f && sincePress < k_PressDuration)
            offset = Mathf.Sin(sincePress / k_PressDuration * Mathf.PI) * m_Height * 0.6f;
        else
            offset = hovered ? -0.002f : 0f;
        ApplyOffset(offset);
    }

    // +Z가 판 안쪽이다
    void ApplyOffset(float offset)
    {
        transform.localPosition = m_RestPosition + Vector3.forward * offset;
        if (m_Label != null)
            m_Label.transform.localPosition = m_LabelRestPosition + Vector3.forward * offset;
    }

    void SetGlow(bool on)
    {
        if (on == m_Glowing || m_Material == null)
            return;
        m_Glowing = on;
        if (on)
            m_Material.EnableKeyword("_EMISSION");
        m_Material.SetColor("_EmissionColor", on ? k_HoverGlow : Color.black);
    }

    protected override bool CanUse(XRBaseInputInteractor interactor, out string prompt)
    {
        switch (m_Kind)
        {
            case Kind.Backspace:
                prompt = "트리거를 눌러 한 글자 지우기";
                break;
            case Kind.Submit:
                prompt = "트리거를 눌러 이 코드의 방에 참가";
                break;
            case Kind.Cancel:
                prompt = "트리거를 눌러 닫기";
                break;
            default:
                prompt = $"트리거를 눌러 {m_Value} 입력";
                break;
        }
        return IsAvailable;
    }

    protected override void OnTriggerPressed(XRBaseInputInteractor interactor)
    {
        m_PressTime = Time.unscaledTime;
        if (m_Keyboard != null)
            m_Keyboard.Press(m_Kind, m_Value);
    }
}
