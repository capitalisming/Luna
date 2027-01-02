namespace Luna.Audio;

public enum Side { A, B }

/// <summary>Two drafts of one device and their history. Everything here is local: no member sends anything to a device,
/// so switching sides changes only what is shown and edited. Applying a side goes through the host like any other curve.
/// For one thread, the one of the user interface.</summary>
public sealed class CurveEditor
{
    /// <summary>Both drafts, and the side that the step leading here has changed.</summary>
    private readonly record struct Step(EqProfile A, EqProfile B, Side Changed);

    public const int Capacity = 64;
    private readonly List<Step> undo = [], redo = [];
    private Step? gesture;

    public CurveEditor(EqProfile original) => Original = A = B = original;

    /// <summary>What Restore returns to: the curve that the device confirmed last, or the one it started with.</summary>
    public EqProfile Original { get; private set; }
    public EqProfile A { get; private set; }
    public EqProfile B { get; private set; }
    /// <summary>The side that is shown and edited. Not the one that the device holds.</summary>
    public Side Active { get; private set; }
    public EqProfile Current => this[Active];
    public EqProfile this[Side side] => side == Side.A ? A : B;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public event Action? Changed;

    private Step Now(Side changed) => new(A, B, changed);

    private void Put(Side side, EqProfile value)
    {
        if (side == Side.A) A = value;
        else B = value;
    }

    private void Remember(Step before)
    {
        if (undo.Count == Capacity) undo.RemoveAt(0);
        undo.Add(before);
        redo.Clear();
    }

    private void Set(Side side, EqProfile value)
    {
        if (this[side] == value) return;
        if (gesture == null) Remember(Now(side));
        Put(side, value);
        Changed?.Invoke();
    }

    /// <summary>Changes the active side. One call is one step, or part of the gesture that is under way.</summary>
    public void Edit(EqProfile value) => Set(Active, value);

    /// <summary>Starts a drag. All edits until End become one step.</summary>
    public void Begin() => gesture ??= Now(Active);

    public void End()
    {
        if (gesture is not { } before) return;
        gesture = null;
        if (before.A != A || before.B != B)
        {
            Remember(before);
            Changed?.Invoke();
        }
    }

    /// <summary>Ends a drag and puts back what was there before it.</summary>
    public void Cancel()
    {
        if (gesture is not { } before) return;
        gesture = null;
        if (before.A == A && before.B == B) return;
        (A, B) = (before.A, before.B);
        Changed?.Invoke();
    }

    /// <summary>Shows and edits the other side. Not a step, the curves stay as they are.</summary>
    public void Switch()
    {
        End();
        Active = Active == Side.A ? Side.B : Side.A;
        Changed?.Invoke();
    }

    /// <summary>Copies one side over the other. The active side stays active.</summary>
    public void Copy(Side from)
    {
        End();
        Set(from == Side.A ? Side.B : Side.A, this[from]);
    }

    /// <summary>Puts the original back on the active side. Can be undone.</summary>
    public void Restore()
    {
        End();
        Edit(Original);
    }

    /// <summary>The device holds this curve now. Drafts and history stay.</summary>
    public void Confirm(EqProfile value) => Original = value;

    public void Undo() => Move(undo, redo);
    public void Redo() => Move(redo, undo);

    private void Move(List<Step> from, List<Step> to)
    {
        Cancel();
        if (from.Count == 0) return;
        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Now(step.Changed));
        // Show the side that changes, or the step would have no visible effect.
        (A, B, Active) = step;
        Changed?.Invoke();
    }
}

/// <summary>One editor per attached device, so drafts and history never reach another one.</summary>
public sealed class CurveEditors
{
    private readonly Dictionary<string, CurveEditor> editors = [];

    /// <summary>The editor of a device. The first call starts it with the curve that the device holds.</summary>
    public CurveEditor For(string instanceId, Func<EqProfile> original)
    {
        if (!editors.TryGetValue(instanceId, out var editor)) editors[instanceId] = editor = new(original());
        return editor;
    }

    /// <summary>Forgets devices that are gone.</summary>
    public void Keep(IEnumerable<string> attached)
    {
        foreach (string id in editors.Keys.Except(attached).ToArray()) editors.Remove(id);
    }
}
