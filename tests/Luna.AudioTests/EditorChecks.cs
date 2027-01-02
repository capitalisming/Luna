using static Check;

internal static class EditorChecks
{
    private static EqProfile Gain(double gain) => new([new(FilterType.Peak, 1000, gain, 1)], 0);

    internal static async Task RunAsync()
    {
        await Case("A and B are independent, and switching is not a step", () =>
        {
            var editor = new CurveEditor(Gain(0));
            editor.Edit(Gain(1));
            editor.Switch();
            editor.Edit(Gain(2));
            Require(editor.A == Gain(1) && editor.B == Gain(2) && editor.Active == Side.B && editor.Current == Gain(2), "sides");
            editor.Switch();
            Require(editor.Current == Gain(1), "the first side changed");
            editor.Undo();
            Require(editor.Active == Side.B && editor.B == Gain(0) && editor.A == Gain(1), "undo shows the side it changes");
            editor.Redo();
            Require(editor.Active == Side.B && editor.B == Gain(2), "redo");
        });
        await Case("copies in both directions can be undone", () =>
        {
            var editor = new CurveEditor(Gain(0));
            editor.Edit(Gain(1));
            editor.Copy(Side.A);
            Require(editor.B == Gain(1) && editor.Active == Side.A, "A to B");
            editor.Edit(Gain(3));
            Require(editor.B == Gain(1), "the copy follows the original");
            editor.Copy(Side.B);
            Require(editor.A == Gain(1), "B to A");
            editor.Undo();
            editor.Undo();
            editor.Undo();
            Require(editor.A == Gain(1) && editor.B == Gain(0), "undone");
        });
        await Case("a drag is one step, an abandoned or empty one is none", () =>
        {
            var editor = new CurveEditor(Gain(0));
            editor.Begin();
            for (int i = 1; i <= 200; i++) editor.Edit(Gain(i / 20d));
            editor.End();
            editor.Undo();
            Require(editor.Current == Gain(0) && !editor.CanUndo && editor.CanRedo, "one step");
            editor.Begin();
            editor.Edit(Gain(5));
            editor.Cancel();
            Require(editor.Current == Gain(0) && !editor.CanUndo && editor.CanRedo, "cancel keeps the history");
            editor.Begin();
            editor.Edit(Gain(5));
            editor.Edit(Gain(0));
            editor.End();
            Require(!editor.CanUndo && editor.CanRedo, "back at the start");
            editor.Edit(Gain(0));
            Require(!editor.CanUndo, "the same value is no step");
        });
        await Case("a new edit after undo drops what could be redone", () =>
        {
            var editor = new CurveEditor(Gain(0));
            editor.Edit(Gain(1));
            editor.Edit(Gain(2));
            editor.Undo();
            editor.Edit(Gain(3));
            Require(!editor.CanRedo, "redo");
            editor.Undo();
            Require(editor.Current == Gain(1), "undo");
        });
        await Case("history is bounded and holds at least 50 steps", () =>
        {
            var editor = new CurveEditor(Gain(0));
            for (int i = 1; i <= 1000; i++) editor.Edit(Gain(i / 100d));
            int steps = 0;
            for (; editor.CanUndo; steps++) editor.Undo();
            Require(steps == CurveEditor.Capacity && steps >= 50 && editor.Current == Gain((1000 - steps) / 100d), $"{steps} steps");
            for (; editor.CanRedo; steps--) editor.Redo();
            Require(steps == 0 && editor.Current == Gain(10), "redo");
        });
        await Case("restore returns to what the device confirmed, and can be undone", () =>
        {
            var editor = new CurveEditor(Gain(0));
            editor.Edit(Gain(4));
            editor.Confirm(Gain(4));
            editor.Edit(Gain(6));
            editor.Restore();
            Require(editor.Current == Gain(4), "restore");
            editor.Undo();
            Require(editor.Current == Gain(6), "undo");
        });
        await Case("every device has its own drafts and history", () =>
        {
            var editors = new CurveEditors();
            var first = editors.For("one", () => Gain(0));
            var second = editors.For("two", () => Gain(0));
            first.Edit(Gain(5));
            Require(!second.CanUndo && second.Current == Gain(0) && ReferenceEquals(first, editors.For("one", () => Gain(9))), "mixed");
            editors.Keep(["two"]);
            Require(editors.For("one", () => Gain(9)) is { CanUndo: false } again && again.Current == Gain(9) && ReferenceEquals(second, editors.For("two", () => Gain(9))), "a device that left is remembered");
        });
    }
}
