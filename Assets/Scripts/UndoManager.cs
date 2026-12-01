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

/// <summary>Estado de um objeto (para restaurar o original).</summary>
public struct ObjectState
{
    public Vector3 localPosition, localScale;
    public Quaternion localRotation;
    public bool active;

    public static ObjectState Capture(Transform t) => new ObjectState
    {
        localPosition = t.localPosition,
        localRotation = t.localRotation,
        localScale = t.localScale,
        active = t.gameObject.activeSelf,
    };

    public void ApplyTo(Transform t)
    {
        t.localPosition = localPosition;
        t.localRotation = localRotation;
        t.localScale = localScale;
        if (t.gameObject.activeSelf != active) t.gameObject.SetActive(active);
    }
}

/// <summary>Restaurar tudo ao original (pode ser desfeito, caso tenha sido sem querer).</summary>
public class RestoreOriginalAction : IUndoableAction
{
    private readonly List<(Transform t, ObjectState before, ObjectState original)> states;

    public RestoreOriginalAction(List<(Transform, ObjectState, ObjectState)> states) { this.states = states; }

    public string Description => "restaurar original";
    public Transform Target => null;

    public void Undo() { foreach (var s in states) if (s.t != null) s.before.ApplyTo(s.t); }
    public void Redo() { foreach (var s in states) if (s.t != null) s.original.ApplyTo(s.t); }
}

/// <summary>
/// Histórico de ações do usuário. No controle ESQUERDO: Y (secundário) desfaz, X (primário) refaz,
/// e segurar Y restaura tudo ao estado original da cena.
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
    [Tooltip("Segurar o botão de desfazer por este tempo (s) restaura tudo ao original")]
    public float resetHoldTime = 1.5f;
    [Tooltip("Depois deste tempo segurando (s), o anel de progresso aparece")]
    public float resetRingDelay = 0.3f;

    public static UndoManager Instance { get; private set; }

    private readonly List<IUndoableAction> history = new List<IUndoableAction>();
    private readonly List<IUndoableAction> redoStack = new List<IUndoableAction>();
    private InputAction ownUndoAction, ownRedoAction;

    // Estado original de cada objeto, capturado na primeira vez que ele é modificado
    private readonly Dictionary<Transform, ObjectState> originals = new Dictionary<Transform, ObjectState>();

    // Segurar o desfazer
    private bool undoHeld;
    private float undoHeldFor;
    private bool resetDone;
    private LineRenderer ring;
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
        ownUndoAction = Bind(undoAction, "Undo", "<XRController>{LeftHand}/{SecondaryButton}", null);
        ownRedoAction = Bind(redoAction, "Redo", "<XRController>{LeftHand}/{PrimaryButton}", OnRedoPressed);
    }

    void OnDisable()
    {
        Unbind(undoAction, ref ownUndoAction, null);
        Unbind(redoAction, ref ownRedoAction, OnRedoPressed);
    }

    // Usa a ação associada no Inspector; se não houver, cria uma com o botão padrão
    private static InputAction Bind(InputActionProperty property, string name, string defaultBinding,
                                    System.Action<InputAction.CallbackContext> callback)
    {
        InputAction assigned = property.action;
        if (assigned != null && assigned.bindings.Count > 0)
        {
            if (callback != null) assigned.performed += callback;
            assigned.Enable();
            return null;
        }

        var own = new InputAction(name, InputActionType.Button);
        own.AddBinding(defaultBinding);
        if (callback != null) own.performed += callback;
        own.Enable();
        return own;
    }

    private static void Unbind(InputActionProperty property, ref InputAction own,
                               System.Action<InputAction.CallbackContext> callback)
    {
        if (own != null)
        {
            if (callback != null) own.performed -= callback;
            own.Disable();
            own.Dispose();
            own = null;
        }
        else if (property.action != null && callback != null)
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
        CaptureOriginal(action);
        history.Add(action);
        while (history.Count > maxActions) history.RemoveAt(0);
        redoStack.Clear(); // uma ação nova invalida o que havia para refazer
    }

    private void OnRedoPressed(InputAction.CallbackContext _) => RedoLast();

    // Guarda o estado de antes da ação, se for a primeira vez que este objeto muda
    // (a ação já foi aplicada: desfaz, captura, refaz)
    private void CaptureOriginal(IUndoableAction action)
    {
        Transform t = action.Target;
        if (t == null || originals.ContainsKey(t)) return;
        action.Undo();
        originals[t] = ObjectState.Capture(t);
        action.Redo();
    }

    // Toque rápido no Y = desfazer; segurar = restaurar tudo ao original
    void Update()
    {
        InputAction action = ownUndoAction ?? undoAction.action;
        bool pressed = action != null && action.IsPressed();

        if (pressed)
        {
            if (!undoHeld)
            {
                undoHeld = true;
                undoHeldFor = 0f;
                resetDone = false;
            }

            undoHeldFor += Time.deltaTime;
            if (!resetDone && undoHeldFor >= resetRingDelay)
            {
                DrawRing(Mathf.Clamp01((undoHeldFor - resetRingDelay) / Mathf.Max(0.01f, resetHoldTime - resetRingDelay)));
            }

            if (!resetDone && undoHeldFor >= resetHoldTime)
            {
                resetDone = true;
                HideRing();
                RestoreAll();
            }
        }
        else if (undoHeld)
        {
            undoHeld = false;
            HideRing();
            if (!resetDone && undoHeldFor < resetHoldTime) UndoLast();
        }
    }

    /// <summary>Restaura todos os objetos modificados ao estado original da cena.</summary>
    public void RestoreAll()
    {
        if (user == null) user = FindFirstObjectByType<User>();
        if (user != null && user.IsBusy) return;

        var states = new List<(Transform, ObjectState, ObjectState)>();
        foreach (var pair in originals)
        {
            if (pair.Key == null) continue;
            ObjectState current = ObjectState.Capture(pair.Key);
            if (Same(current, pair.Value)) continue;
            states.Add((pair.Key, current, pair.Value));
        }

        if (states.Count == 0)
        {
            ShowMessage("Já está no estado original");
            return;
        }

        var restore = new RestoreOriginalAction(states);
        restore.Redo();
        history.Add(restore);
        while (history.Count > maxActions) history.RemoveAt(0);
        redoStack.Clear();

        ShowMessage("Projeto restaurado ao original  (Y desfaz)");
        foreach (var s in states) StartCoroutine(Flash(s.Item1));
    }

    private static bool Same(ObjectState a, ObjectState b) =>
        a.active == b.active
        && (a.localPosition - b.localPosition).sqrMagnitude < 1e-8f
        && (a.localScale - b.localScale).sqrMagnitude < 1e-8f
        && Quaternion.Angle(a.localRotation, b.localRotation) < 0.01f;

    // Anel de progresso perto da mão esquerda enquanto o Y está seguro
    private void DrawRing(float progress)
    {
        if (ring == null)
        {
            var go = new GameObject("Anel de restaurar");
            go.layer = 2; // Ignore Raycast
            ring = go.AddComponent<LineRenderer>();
            ring.useWorldSpace = true;
            ring.material = new Material(Shader.Find("Sprites/Default"));
            ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.receiveShadows = false;
            ring.startWidth = ring.endWidth = 0.006f;
            ring.startColor = ring.endColor = messageColor;
        }

        Vector3 center = GetMessagePosition();
        Transform head = Camera.main != null ? Camera.main.transform : null;
        Vector3 normal = head != null ? (head.position - center).normalized : Vector3.forward;
        Vector3 u = Vector3.Cross(normal, Vector3.up);
        if (u.sqrMagnitude < 1e-4f) u = Vector3.right;
        u.Normalize();
        Vector3 v = Vector3.Cross(normal, u);
        const float radius = 0.035f;

        int count = Mathf.Max(2, Mathf.CeilToInt(48 * progress) + 1);
        ring.positionCount = count;
        for (int i = 0; i < count; i++)
        {
            float angle = (i / (float)(count - 1)) * progress * Mathf.PI * 2f;
            ring.SetPosition(i, center + (v * Mathf.Cos(angle) + u * Mathf.Sin(angle)) * radius);
        }
        ring.enabled = true;
    }

    private void HideRing()
    {
        if (ring != null) ring.enabled = false;
    }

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
