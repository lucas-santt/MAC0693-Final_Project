using UnityEngine;

/// <summary>
/// Tipo de uma parede (ou pilar). Estruturais não podem ser modificadas pelo usuário;
/// paredes de alvenaria podem mudar de altura, largura, receber janelas e ser removidas.
/// Na janela Scene, cada trecho é contornado em vermelho (estrutural) ou verde (alvenaria).
/// </summary>
[DisallowMultipleComponent]
public class WallInfo : MonoBehaviour
{
    public enum WallType { Estrutural, Alvenaria }

    public WallType type = WallType.Alvenaria;

    public bool IsStructural => type == WallType.Estrutural;
    public bool IsEditable => type == WallType.Alvenaria;

    /// <summary>Tipo da parede de um objeto atingido (procura no objeto e nos pais). Sem WallInfo = alvenaria.</summary>
    public static WallType TypeOf(Transform t)
    {
        WallInfo info = t != null ? t.GetComponentInParent<WallInfo>() : null;
        return info != null ? info.type : WallType.Alvenaria;
    }

#if UNITY_EDITOR
    /// <summary>Mostrar os contornos coloridos na janela Scene.</summary>
    public static bool showGizmos = true;

    void OnDrawGizmos()
    {
        if (!showGizmos) return;
        Renderer r = GetComponentInChildren<Renderer>();
        if (r == null) return;

        Bounds b = r.bounds;
        Color c = IsStructural ? new Color(1f, 0.2f, 0.2f) : new Color(0.2f, 0.9f, 0.3f);
        Gizmos.color = new Color(c.r, c.g, c.b, 0.12f);
        Gizmos.DrawCube(b.center, b.size);
        Gizmos.color = c;
        Gizmos.DrawWireCube(b.center, b.size);
    }
#endif
}
