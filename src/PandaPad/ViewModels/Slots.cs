using System;
using System.Windows.Media;
using PandaPad.Core.Model;
using PandaPad.Infrastructure;

namespace PandaPad.ViewModels
{
    /// <summary>State of one physical input as shown on the keyboard visual.</summary>
    public sealed class InputSlot : ObservableObject
    {
        public InputId Id { get; }
        public Color HoldColor { get; }

        public InputSlot(InputId id, Color color)
        {
            Id = id;
            HoldColor = color;
        }

        private string _title = "";
        public string Title { get => _title; set => Set(ref _title, value); }

        private string _label = "";
        /// <summary>Short text shown in the callout (custom label or action summary).</summary>
        public string Label { get => _label; set => Set(ref _label, value); }

        private string _kindIcon = "I.None";
        public string KindIcon { get => _kindIcon; set => Set(ref _kindIcon, value); }

        private bool _isAssigned;
        public bool IsAssigned { get => _isAssigned; set => Set(ref _isAssigned, value); }

        private bool _isSelected;
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

        private bool _isChanged;
        /// <summary>Differs from what this computer last wrote to the keyboard.</summary>
        public bool IsChanged { get => _isChanged; set => Set(ref _isChanged, value); }

        private bool _hasError;
        public bool HasError { get => _hasError; set => Set(ref _hasError, value); }

        /// <summary>Raised when the physical input was pressed (detected from the keyboard's own output).</summary>
        public event EventHandler? Pressed;
        public void FirePressed() => Pressed?.Invoke(this, EventArgs.Empty);
    }

    public sealed class RouteItem : ObservableObject
    {
        public Guid Id { get; }
        public RouteItem(Guid id) { Id = id; }

        private string _name = "";
        public string Name { get => _name; set => Set(ref _name, value); }

        private string _summary = "";
        public string Summary { get => _summary; set => Set(ref _summary, value); }

        private bool _isActive;
        public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

        private bool _isOnDevice;
        public bool IsOnDevice { get => _isOnDevice; set => Set(ref _isOnDevice, value); }
    }
}
