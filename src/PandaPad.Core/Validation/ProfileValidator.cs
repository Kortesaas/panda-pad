using System.Collections.Generic;
using System.Linq;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;

namespace PandaPad.Core.Validation
{
    public enum IssueSeverity { Warning, Error }

    /// <summary>A problem found before writing. <see cref="Code"/> is a stable key for localization.</summary>
    public sealed class ValidationIssue
    {
        public InputId? Input { get; }
        public IssueSeverity Severity { get; }
        public string Code { get; }
        public int Value { get; }

        public ValidationIssue(InputId? input, IssueSeverity severity, string code, int value = 0)
        {
            Input = input; Severity = severity; Code = code; Value = value;
        }

        public override string ToString() => $"{Severity} {Input} {Code} {Value}";
    }

    /// <summary>Checks a Route against the verified firmware limits before anything is sent.</summary>
    public static class ProfileValidator
    {
        public const int MaxLabelLength = 24;

        public static IReadOnlyList<ValidationIssue> Validate(Profile profile)
        {
            var issues = new List<ValidationIssue>();
            foreach (var input in Inputs.All)
                issues.AddRange(ValidateBinding(input, profile[input]));
            return issues;
        }

        public static IEnumerable<ValidationIssue> ValidateBinding(InputId input, Binding binding)
        {
            if (binding.Label != null && binding.Label.Length > MaxLabelLength)
                yield return new ValidationIssue(input, IssueSeverity.Warning, "labelTooLong", MaxLabelLength);

            foreach (var issue in ValidateAction(input, binding.Action))
                yield return issue;
        }

        public static IEnumerable<ValidationIssue> ValidateAction(InputId? input, InputAction action)
        {
            switch (action)
            {
                case KeySequenceAction seq:
                    if (seq.Steps.Count == 0)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "sequenceEmpty");
                    if (seq.Steps.Count > DeviceLimits.MaxSequenceSteps)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "sequenceTooLong", DeviceLimits.MaxSequenceSteps);
                    foreach (var step in seq.Steps)
                    {
                        if (step.IsEmpty)
                        {
                            yield return new ValidationIssue(input, IssueSeverity.Error, "stepEmpty");
                            break;
                        }
                        if (step.Usage != 0 && (step.Usage < 0x04 || step.Usage > 0xE7))
                        {
                            yield return new ValidationIssue(input, IssueSeverity.Error, "usageInvalid", step.Usage);
                            break;
                        }
                        if (step.Usage != 0 && !KeyCatalog.IsKnown(step.Usage))
                            yield return new ValidationIssue(input, IssueSeverity.Warning, "usageUnknown", step.Usage);
                    }
                    break;

                case MediaAction media:
                    if (media.Usage == 0 || media.Usage > 0x03FF)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "mediaInvalid", media.Usage);
                    else if (ActionCatalog.FindMedia(media.Usage) == null)
                        yield return new ValidationIssue(input, IssueSeverity.Warning, "mediaUnknown", media.Usage);
                    break;

                case MouseAction mouse:
                    if (mouse.Buttons == MouseButtons.None && mouse.DeltaX == 0 && mouse.DeltaY == 0 && mouse.Wheel == 0)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "mouseEmpty");
                    if (((byte)mouse.Buttons & 0xE0) != 0)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "mouseButtonsInvalid");
                    if (mouse.DeltaX == sbyte.MinValue || mouse.DeltaY == sbyte.MinValue || mouse.Wheel == sbyte.MinValue)
                        yield return new ValidationIssue(input, IssueSeverity.Error, "mouseRange");
                    break;

                case LaunchAppAction app:
                    if (string.IsNullOrWhiteSpace(app.Path))
                        yield return new ValidationIssue(input, IssueSeverity.Error, "appEmpty");
                    else if (!PathExists(app.Path))
                        yield return new ValidationIssue(input, IssueSeverity.Warning, "appMissing");
                    break;
            }
        }

        private static bool PathExists(string path)
        {
            try { return System.IO.File.Exists(path) || System.IO.Directory.Exists(path); }
            catch { return false; }
        }

        public static bool CanWrite(IEnumerable<ValidationIssue> issues) => issues.All(i => i.Severity != IssueSeverity.Error);
    }
}
