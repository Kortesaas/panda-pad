using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PandaPad.Core.Model;
using PandaPad.Core.Storage;
using PandaPad.Localization;
using PandaPad.ViewModels;
using MouseAction = PandaPad.Core.Model.MouseAction;

namespace PandaPad.Views
{
    public partial class KeyEditorPanel : UserControl
    {

        public KeyEditorPanel()
        {
            InitializeComponent();
        }

        private MainViewModel Vm => (MainViewModel)DataContext;
        private EditorViewModel Ed => Vm.Editor;

        /// <summary>Set by the window so dialogs can be shown.</summary>
        public System.Func<string, string, string, System.Threading.Tasks.Task<string?>>? Prompt { get; set; }

        private void Copy_Click(object sender, RoutedEventArgs e) => Vm.CopySelected();
        private void Paste_Click(object sender, RoutedEventArgs e) => Vm.PasteSelected();
        private void Clear_Click(object sender, RoutedEventArgs e) => Vm.ClearSelected();

        private void KnobPreset_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is KnobPreset p)
                Ed.ApplyKnobPreset(p);
        }

        private void Record_Click(object sender, RoutedEventArgs e) => Ed.StartRecording(append: false);
        private void AddStep_Click(object sender, RoutedEventArgs e) => Ed.StartRecording(append: true);
        private void StopRecord_Click(object sender, RoutedEventArgs e) => Ed.StopRecording();

        private void StepUp_Click(object sender, RoutedEventArgs e) => Ed.MoveStep((int)((FrameworkElement)sender).Tag, -1);
        private void StepDown_Click(object sender, RoutedEventArgs e) => Ed.MoveStep((int)((FrameworkElement)sender).Tag, +1);
        private void StepRemove_Click(object sender, RoutedEventArgs e) => Ed.RemoveStep((int)((FrameworkElement)sender).Tag);

        private void Mod_Changed(object sender, RoutedEventArgs e)
        {
            Ed.ModCtrl = ModCtrl.IsChecked == true;
            Ed.ModShift = ModShift.IsChecked == true;
            Ed.ModAlt = ModAlt.IsChecked == true;
            Ed.ModAltGr = ModAltGr.IsChecked == true;
            Ed.ModWin = ModWin.IsChecked == true;
        }

        private byte? SelectedKey => (KeyList.SelectedItem as PickItem)?.Value is byte b ? b : null;

        private void SetKey_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedKey is byte usage) Ed.PickKey(usage, append: false);
        }

        private void AddKey_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedKey is byte usage) Ed.PickKey(usage, append: true);
        }

        private void KeyList_DoubleClick(object sender, MouseButtonEventArgs e) => SetKey_Click(sender, e);

        private void KeyList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SetKey_Click(sender, e);
                e.Handled = true;
            }
        }

        private void MediaList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MediaList.SelectedItem is not PickItem item) return;
            Ed.PickMedia((ushort)item.Value);
            MediaList.SelectedItem = null;
        }

        private void MouseList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MouseList.SelectedItem is not PickItem item) return;
            Ed.PickMouse((MouseAction)item.Value);
            MouseList.SelectedItem = null;
        }

        private void ChooseApp_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("Editor.ChooseApp"),
                Filter = Loc.T("File.AppFilter") + "|*.exe;*.lnk;*.bat;*.cmd|" + Loc.T("File.AllFiles") + "|*.*",
                DereferenceLinks = true, // a picked Start menu shortcut resolves to its program
                InitialDirectory = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles),
            };
            if (Ed.HasApp && System.IO.File.Exists(Ed.AppPath))
                dlg.InitialDirectory = System.IO.Path.GetDirectoryName(Ed.AppPath);
            if (dlg.ShowDialog(Window.GetWindow(this)) == true)
                Ed.PickApp(dlg.FileName);
        }

        private void ChooseFolder_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = Loc.T("Editor.ChooseFolder"), ShowNewFolderButton = false };
            if (Ed.HasApp && System.IO.Directory.Exists(Ed.AppPath))
                dlg.SelectedPath = Ed.AppPath;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                Ed.PickApp(dlg.SelectedPath);
        }

        private void LabelBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox tb)
            {
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        private void Macros_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = MacroMenuButton, Placement = PlacementMode.Bottom };
            foreach (var item in Ed.SavedMacros)
            {
                var macro = (SavedMacro)item.Value;
                var mi = new MenuItem { Header = item.Name, InputGestureText = item.Hint ?? "" };
                mi.Click += (_, _) => Ed.UseMacro(macro);
                menu.Items.Add(mi);
            }
            if (Ed.SavedMacros.Count == 0)
                menu.Items.Add(new MenuItem { Header = Loc.T("Macro.None"), IsEnabled = false });
            menu.Items.Add(new Separator());
            var save = new MenuItem { Header = Loc.T("Macro.SaveCurrent"), IsEnabled = Ed.HasSteps };
            save.Click += async (_, _) =>
            {
                if (Prompt == null) return;
                string? name = await Prompt(Loc.T("Macro.SaveTitle"), Loc.T("Macro.SaveMessage"), Vm.Current[Vm.SelectedInput].Label ?? Ed.Summary);
                if (!string.IsNullOrWhiteSpace(name)) Ed.SaveAsMacro(name!);
            };
            menu.Items.Add(save);
            if (Ed.SavedMacros.Count > 0)
            {
                var manage = new MenuItem { Header = Loc.T("Macro.Delete") };
                foreach (var item in Ed.SavedMacros.ToList())
                {
                    var macro = (SavedMacro)item.Value;
                    var del = new MenuItem { Header = item.Name };
                    del.Click += (_, _) => Ed.DeleteMacro(macro);
                    manage.Items.Add(del);
                }
                menu.Items.Add(manage);
            }
            menu.IsOpen = true;
        }
    }
}
