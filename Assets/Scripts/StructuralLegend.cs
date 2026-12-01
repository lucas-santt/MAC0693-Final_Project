using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Legenda das paredes estruturais: enquanto o grab do controle esquerdo estiver apertado,
/// todas as paredes e pilares estruturais (WallInfo) ficam destacados em vermelho escuro.
/// Coloque este componente em qualquer objeto da cena (ex.: junto do User).
/// </summary>
public class StructuralLegend : MonoBehaviour
{
    [Tooltip("Ação de botão. Se ficar vazia, usa o grab do controle ESQUERDO.")]
    public InputActionProperty legendAction;

    [Tooltip("Cor das paredes estruturais enquanto a legenda está ativa")]
    public Color structuralColor = new Color(0.55f, 0.12f, 0.1f);

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private InputAction ownAction;
    private bool showing;
    private readonly List<Renderer> highlighted = new List<Renderer>();
    private MaterialPropertyBlock block;

    void OnEnable()
    {
        InputAction assigned = legendAction.action;
        if (assigned != null && assigned.bindings.Count > 0)
        {
            assigned.Enable();
        }
        else
        {
            ownAction = new InputAction("Structural Legend", InputActionType.Button);
            ownAction.AddBinding("<XRController>{LeftHand}/{GripButton}");
            ownAction.Enable();
        }
    }

    void OnDisable()
    {
        Hide();
        if (ownAction != null)
        {
            ownAction.Disable();
            ownAction.Dispose();
            ownAction = null;
        }
    }

    void Update()
    {
        InputAction action = ownAction ?? legendAction.action;
        bool pressed = action != null && action.IsPressed();

        if (pressed && !showing) Show();
        else if (!pressed && showing) Hide();
    }

    private void Show()
    {
        showing = true;
        highlighted.Clear();
        block ??= new MaterialPropertyBlock();

        // A cor vai por MaterialPropertyBlock, sem tocar nos materiais (não briga com o destaque do laser)
        block.SetColor(BaseColorId, structuralColor);
        block.SetColor(ColorId, structuralColor);

        foreach (WallInfo info in FindObjectsByType<WallInfo>(FindObjectsSortMode.None))
        {
            if (!info.IsStructural) continue;
            foreach (Renderer r in info.GetComponentsInChildren<Renderer>())
            {
                r.SetPropertyBlock(block);
                highlighted.Add(r);
            }
        }
    }

    private void Hide()
    {
        showing = false;
        foreach (Renderer r in highlighted)
        {
            if (r != null) r.SetPropertyBlock(null);
        }
        highlighted.Clear();
    }
}
