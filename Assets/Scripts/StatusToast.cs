using TMPro;
using UnityEngine;

/// <summary>
/// Aviso curto flutuando no VR (ex.: "Parede estrutural – não pode ser modificada", "Desfeito: ...").
/// Uso: StatusToast.Show("texto", posição, cor). Cria o objeto sozinho na primeira vez.
/// </summary>
public class StatusToast : MonoBehaviour
{
    private static StatusToast instance;

    private TextMeshPro label;
    private Transform head;
    private Vector3 anchor;
    private float shownAt = float.NegativeInfinity;
    private float duration;

    private const float FadeTime = 0.3f;

    /// <summary>Mostra um aviso perto de 'worldPosition', virado para o rosto, por 'seconds' segundos.</summary>
    public static void Show(string text, Vector3 worldPosition, Color color, float seconds = 2f)
    {
        if (instance == null)
        {
            var go = new GameObject("Aviso (StatusToast)");
            instance = go.AddComponent<StatusToast>();
            instance.Create();
        }
        instance.Display(text, worldPosition, color, seconds);
    }

    private void Create()
    {
        gameObject.layer = 2; // Ignore Raycast

        label = gameObject.AddComponent<TextMeshPro>();
        if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
        label.rectTransform.sizeDelta = new Vector2(0.5f, 0.12f);
        label.enableAutoSizing = true;
        label.fontSizeMin = 0.01f;
        label.fontSizeMax = 1.5f;
        label.alignment = TextAlignmentOptions.Center;
        label.outlineWidth = 0.25f;
        label.outlineColor = new Color(0f, 0f, 0f, 0.9f);
        label.alpha = 0f;
    }

    private void Display(string text, Vector3 worldPosition, Color color, float seconds)
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;

        label.text = text;
        label.color = color;
        duration = seconds;
        shownAt = Time.time;

        // Um pouco à frente do ponto, na direção do rosto, para não entrar na parede
        anchor = head != null ? Vector3.MoveTowards(worldPosition, head.position, 0.15f) : worldPosition;
    }

    void LateUpdate()
    {
        if (label == null) return;

        float age = Time.time - shownAt;
        float alpha = age < duration ? 1f : Mathf.Clamp01(1f - (age - duration) / FadeTime);
        label.alpha = alpha;
        if (alpha <= 0f || head == null) return;

        // Escala com a distância para continuar legível de longe
        Vector3 toHead = head.position - anchor;
        float distance = toHead.magnitude;
        transform.position = anchor;
        transform.rotation = Quaternion.LookRotation(-toHead.normalized, head.up);
        transform.localScale = Vector3.one * Mathf.Clamp(distance * 0.4f, 0.3f, 4f);
    }
}
