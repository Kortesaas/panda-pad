using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PandaPad.Views
{
    public partial class WelcomeOverlay : UserControl
    {
        public event EventHandler? Done;

        public WelcomeOverlay()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                var pop = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } };
                EmblemScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                EmblemScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(250) };
                Copy.BeginAnimation(OpacityProperty, fade);
                CopyShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(250), EasingFunction = new CubicEase() });
                StartButton.Focus();
            };
        }

        private void Start_Click(object sender, RoutedEventArgs e)
        {
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
            fade.Completed += (_, _) => Done?.Invoke(this, EventArgs.Empty);
            BeginAnimation(OpacityProperty, fade);
        }
    }
}
