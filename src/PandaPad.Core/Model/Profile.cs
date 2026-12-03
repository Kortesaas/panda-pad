using System;
using System.Collections.Generic;
using System.Linq;

namespace PandaPad.Core.Model
{
    /// <summary>An action assigned to one input, with an optional user-facing label.</summary>
    public sealed class Binding : IEquatable<Binding>
    {
        public static readonly Binding Empty = new(NoAction.Instance);

        public InputAction Action { get; }

        /// <summary>Optional custom name shown on the keyboard, e.g. "Copy" or "Mic".</summary>
        public string? Label { get; }

        public Binding(InputAction action, string? label = null)
        {
            Action = action ?? NoAction.Instance;
            Label = string.IsNullOrWhiteSpace(label) ? null : label!.Trim();
        }

        public bool IsEmpty => Action is NoAction;
        public Binding WithLabel(string? label) => new(Action, label);
        public Binding WithAction(InputAction action) => new(action, Label);

        public bool Equals(Binding? other) => other != null && Action.Equals(other.Action) && Label == other.Label;
        public override bool Equals(object? obj) => obj is Binding b && Equals(b);
        public override int GetHashCode() => Action.GetHashCode() ^ (Label?.GetHashCode() ?? 0);
    }

    /// <summary>
    /// A complete keyboard configuration ("Route"): one binding per input plus the
    /// lighting mode. Immutable; every edit produces a new instance, which makes
    /// undo/redo and change detection trivial.
    /// </summary>
    public sealed class Profile
    {
        private readonly Dictionary<InputId, Binding> _bindings;

        public Guid Id { get; }
        public string Name { get; }
        public LightingMode Lighting { get; }
        public DateTime CreatedUtc { get; }
        public DateTime ModifiedUtc { get; }

        public Profile(Guid id, string name, IReadOnlyDictionary<InputId, Binding>? bindings = null,
            LightingMode lighting = LightingMode.Reactive, DateTime? createdUtc = null, DateTime? modifiedUtc = null)
        {
            Id = id;
            Name = string.IsNullOrWhiteSpace(name) ? "Route" : name.Trim();
            Lighting = lighting;
            CreatedUtc = createdUtc ?? DateTime.UtcNow;
            ModifiedUtc = modifiedUtc ?? CreatedUtc;
            _bindings = new Dictionary<InputId, Binding>();
            foreach (var input in Inputs.All)
                _bindings[input] = bindings != null && bindings.TryGetValue(input, out var b) && b != null ? b : Binding.Empty;
        }

        public static Profile CreateBlank(string name) => new(Guid.NewGuid(), name);

        public Binding this[InputId input] => _bindings[input];
        public IReadOnlyDictionary<InputId, Binding> Bindings => _bindings;

        public int AssignedCount => _bindings.Values.Count(b => !b.IsEmpty);

        public Profile With(InputId input, Binding binding)
        {
            var copy = new Dictionary<InputId, Binding>(_bindings) { [input] = binding };
            return new Profile(Id, Name, copy, Lighting, CreatedUtc, DateTime.UtcNow);
        }

        public Profile WithName(string name) => new(Id, name, _bindings, Lighting, CreatedUtc, DateTime.UtcNow);
        public Profile WithLighting(LightingMode mode) => new(Id, Name, _bindings, mode, CreatedUtc, DateTime.UtcNow);
        public Profile WithBindings(IReadOnlyDictionary<InputId, Binding> bindings) => new(Id, Name, bindings, Lighting, CreatedUtc, DateTime.UtcNow);

        /// <summary>A copy with a new identity, e.g. for "duplicate" or "import".</summary>
        public Profile CloneAs(string name) => new(Guid.NewGuid(), name, _bindings, Lighting);

        /// <summary>True when both profiles would produce the same device configuration.</summary>
        public bool SameConfiguration(Profile other) =>
            other != null && Lighting == other.Lighting && Inputs.All.All(i => this[i].Action.Equals(other[i].Action));

        /// <summary>True when everything the user can see (actions, labels, lighting, name) is equal.</summary>
        public bool SameContent(Profile other) =>
            other != null && Name == other.Name && Lighting == other.Lighting && Inputs.All.All(i => this[i].Equals(other[i]));
    }
}
