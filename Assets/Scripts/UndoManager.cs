using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Uma ação que pode ser desfeita (padrão Command).</summary>
public interface IUndoableAction
{
    /// <summary>Texto curto mostrado ao desfazer, ex.: "altura da parede".</summary>
    string Description { get; }
    /// <summary>Objeto afetado (pisca ao desfazer). Pode ser nulo.</summary>
    Transform Target { get; }
    void Undo();
    void Redo();
}

/// <summary>Desfaz/refaz uma mudança de posição, rotação e/ou escala de um objeto.</summary>
public class TransformChangeAction : IUndoableAction
{
    private readonly Transform target;
    private readonly Vector3 beforePosition, beforeScale, afterPosition, afterScale;
    private readonly Quaternion beforeRotation, afterRotation;

    public string Description { get; }
    public Transform Target => target;

    /// <summary>
    /// Recebe o estado ANTES da mudança (coordenadas locais). O estado DEPOIS é lido do objeto agora,
    /// então crie a ação logo ao terminar o gesto.
    /// </summary>
    public TransformChangeAction(Transform target, Vector3 localPosition, Quaternion localRotation, Vector3 localScale, string description)
    {
        this.target = target;
        beforePosition = localPosition;
        beforeRotation = localRotation;
        beforeScale = localScale;
        afterPosition = target.localPosition;
        afterRotation = target.localRotation;
        afterScale = target.localScale;
        Description = description;
    }

    public void Undo() => Apply(beforePosition, beforeRotation, beforeScale);
    public void Redo() => Apply(afterPosition, afterRotation, afterScale);

    private void Apply(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (target == null) return;
        target.localPosition = position;
        target.localRotation = rotation;
        target.localScale = scale;
    }
}

/// <summary>
/// Histórico de ações do usuário. No controle ESQUERDO: Y (secundário) desfaz, X (primário) refaz.
/// Criado automaticamente ao carregar a cena; não precisa colocar na cena.
/// </summary>
public class UndoManager : MonoBehaviour
{
    [Tooltip("Ação de botão. Se ficar vazia, usa o botão secundário (Y) do controle ESQUERDO.")]
    public InputActionProperty undoAction;
    [Tooltip("Ação de botão. Se ficar vazia, usa o botão primário (X) do controle ESQUERDO.")]
    public InputActionProperty redoAction;
    [Tooltip("Quantas ações ficam guardadas")]
    public int maxActions = 20;
    public Color messageColor = new Color(1f, 0.85f, 0.3f);
    [Tooltip("Cor do piscar no objeto desfeito")]
    public Color flashColor = new Color(1f, 0.9f, 0.4f);

    public static UndoManager Instance { get; private set; }

    private readonly List<IUndoableAction> history = new List<IUndoableAction>();
    private readonly List<IUndoableAction> redoStack = new List<IUndoableAction>();
    private InputAction ownUndoAction, ownRedoAction;
    private User user;
    private Transform leftHand;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    public int Count => history.Count;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreate()
    {
        if (FindFirstObjectByType<UndoManager>() == null)
        {
            new GameObject("UndoManager").AddComponent<UndoManager>();
        }
    }

    /// <summary>Registra uma ação no histórico (chamado ao terminar cada gesto).</summary>
    public static void Record(IUndoableAction action)
    {
        if (action == null) return;
        if (Instance == null) new GameObject("UndoManager").AddComponent<UndoManager>();
        Instance.Push(action);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    void OnEnable()
    {
        ownUndoAction = Bind(undoAction, "Undo", "<XRController>{LeftHand}/{SecondaryButton}", OnUndoPressed);
        ownRedoAction = Bind(redoAction, "Redo", "<XRController>{LeftHand}/{PrimaryButton}", OnRedoPressed);
    }

    void OnDisable()
    {
        Unbind(undoAction, ref ownUndoAction, OnUndoPressed);
        Unbind(redoAction, ref ownRedoAction, OnRedoPressed);
    }

    // Usa a ação associada no Inspector; se não houver, cria uma com o botão padrão
    private static InputAction Bind(InputActionProperty property, string name, string defaultBinding,
                                    System.Action<InputAction.CallbackContext> callback)
    {
        InputAction assigned = property.action;
        if (assigned != null && assigned.bindings.Count > 0)
        {
            assigned.performed += callback;
            assigned.Enable();
            return null;
        }

        var own = new InputAction(name, InputActionType.Button);
        own.AddBinding(defaultBinding);
        own.performed += callback;
        own.Enable();
        return own;
    }

    private static void Unbind(InputActionProperty property, ref InputAction own,
                               System.Action<InputAction.CallbackContext> callback)
    {
        if (own != null)
        {
            own.performed -= callback;
            own.Disable();
            own.Dispose();
            own = null;
        }
        else if (property.action != null)
        {
            property.action.performed -= callback;
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Push(IUndoableAction action)
    {
        history.Add(action);
        while (history.Count > maxActions) history.RemoveAt(0);
        redoStack.Clear(); // uma ação nova invalida o que havia para refazer
    }

    private void OnUndoPressed(InputAction.CallbackContext _) => UndoLast();
    private void OnRedoPressed(InputAction.CallbackContext _) => RedoLast();

    /// <summary>Desfaz a última ação (também pode ser ligado a um botão de interface).</summary>
    public void UndoLast()
    {
        // Não desfaz no meio de um gesto (o objeto agarrado seria sobrescrito no frame seguinte)
        if (user == null) user = FindFirstObjectByType<User>();
        if (user != null && user.IsBusy) return;

        if (history.Count == 0)
        {
            ShowMessage("Nada para desfazer");
            return;
        }

        IUndoableAction action = history[history.Count - 1];
        history.RemoveAt(history.Count - 1);
        action.Undo();
        redoStack.Add(action);

        ShowMessage($"Desfeito: {action.Description}");
        if (action.Target != null) StartCoroutine(Flash(action.Target));
    }

    /// <summary>Refaz a última ação desfeita.</summary>
    public void RedoLast()
    {
        if (user == null) user = FindFirstObjectByType<User>();
        if (user != null && user.IsBusy) return;

        if (redoStack.Count == 0)
        {
            ShowMessage("Nada para refazer");
            return;
        }

        IUndoableAction action = redoStack[redoStack.Count - 1];
        redoStack.RemoveAt(redoStack.Count - 1);
        action.Redo();
        history.Add(action);

        ShowMessage($"Refeito: {action.Description}");
        if (action.Target != null) StartCoroutine(Flash(action.Target));
    }

    private void ShowMessage(string text)
    {
        StatusToast.Show(text, GetMessagePosition(), messageColor, 1.5f);
    }

    // Perto da mão esquerda; sem ela, à frente do rosto
    private Vector3 GetMessagePosition()
    {
        if (leftHand == null || !leftHand.gameObject.activeInHierarchy) leftHand = FindLeftHand();
        Transform head = Camera.main != null ? Camera.main.transform : null;

        if (leftHand != null) return leftHand.position + Vector3.up * 0.12f;
        if (head != null) return head.position + head.forward * 0.8f;
        return Vector3.zero;
    }

    private static Transform FindLeftHand()
    {
        XROrigin origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) return null;
        foreach (string name in new[] { "Left Controller", "LeftHand Controller", "Left Hand Controller", "Left Hand" })
        {
            foreach (Transform t in origin.GetComponentsInChildren<Transform>(false))
            {
                if (t.name == name) return t;
            }
        }
        return null;
    }

    // Pisca o objeto duas vezes para mostrar o que voltou
    private IEnumerator Flash(Transform target)
    {
        var renderers = target.GetComponentsInChildren<Renderer>();
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColorId, flashColor);
        block.SetColor(ColorId, flashColor);

        for (int i = 0; i < 2; i++)
        {
            foreach (Renderer r in renderers) if (r != null) r.SetPropertyBlock(block);
            yield return new WaitForSeconds(0.12f);
            foreach (Renderer r in renderers) if (r != null) r.SetPropertyBlock(null);
            yield return new WaitForSeconds(0.12f);
        }
    }
}
