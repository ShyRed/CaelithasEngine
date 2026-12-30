using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.UI;

// The UI kit's Scripted Run steps, which name controls by the text they show:
// --point <text>: the pointer moves onto that control, which makes the mouse the Active Device, and the step is done once
// it is hovered. A Screen higher than the window scrolls to it. Runs by mouse alone follow it with --press MouseButton/Left.
// --expect-focus <text>: done once focus is on that control. Fails the run, naming what has focus, if it is not there
// within a few Frames.
// Both count only Frames that draw a Screen, so they wait out the splash, and fail after WaitFrames of them.
internal static class UiSteps
{
    // Enough for a press to reach ImGui's nav and a Screen to change, with margin; a missing control fails fast.
    private const int WaitFrames = 30;

    public static void Add(ScriptedRun run, Func<Ui> ui)
    {
        run.AddStep("--point", text => new PointStep(ui, Text(text, "--point")), example: "Settings");
        run.AddStep("--expect-focus", text => new ExpectFocusStep(ui, Text(text, "--expect-focus")), example: "Play");
    }

    private static string Text(string text, string flag) => !string.IsNullOrWhiteSpace(text)
        ? text
        : throw new ArgumentException($"{flag} needs the text a control shows, such as {flag} Settings.", nameof(text));

    // The Frames that drew a Screen since the step started; the step fails once it passes WaitFrames.
    private abstract class UiStep(Func<Ui> ui, string text) : IScriptedStep
    {
        private long _firstFrame = -1;

        protected Ui Ui => ui();

        protected string Label { get; } = text;

        protected int Hash { get; } = string.GetHashCode(text.AsSpan());

        public StepStatus Advance()
        {
            var kit = Ui;
            if (_firstFrame < 0)
            {
                _firstFrame = kit.ScreenFrames;
            }

            return Check(kit) ? StepStatus.Done
                : kit.ScreenFrames - _firstFrame > WaitFrames ? StepStatus.Failed(Failure(kit))
                : StepStatus.Running;
        }

        protected abstract bool Check(Ui kit);

        protected abstract string Failure(Ui kit);
    }

    private sealed class PointStep(Func<Ui> ui, string text) : UiStep(ui, text)
    {
        private uint _target;

        protected override bool Check(Ui kit)
        {
            if (_target != 0 && kit.HoveredControl == _target)
            {
                return true;
            }

            foreach (var control in kit.Controls)
            {
                if (control.TextHash == Hash)
                {
                    _target = control.Id;
                    kit.PointAt(in control);
                    break;
                }
            }

            return false;
        }

        protected override string Failure(Ui kit) => _target == 0
            ? $"No control on the Screen shows '{Label}'"
            : $"The pointer is on '{Label}' but it is not hovered";
    }

    private sealed class ExpectFocusStep(Func<Ui> ui, string text) : UiStep(ui, text)
    {
        protected override bool Check(Ui kit)
        {
            foreach (var control in kit.Controls)
            {
                if (control.Id == kit.FocusedControl)
                {
                    return control.TextHash == Hash;
                }
            }

            return false;
        }

        protected override string Failure(Ui kit) => $"Focus is on '{kit.FocusedText}', not on '{Label}'";
    }
}
