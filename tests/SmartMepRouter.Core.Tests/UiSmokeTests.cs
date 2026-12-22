using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using SmartMepRouter.UI.Settings;
using SmartMepRouter.UI.ViewModels;
using SmartMepRouter.UI.Views;
using Xunit;

namespace SmartMepRouter.Core.Tests
{
    /// <summary>
    /// The dialog's XAML only fails at runtime (inside Revit), so load it here on an STA thread and
    /// exercise the bindings that previously did not reach the view model.
    /// </summary>
    public class UiSmokeTests
    {
        private static void RunSta(Action action)
        {
            Exception? error = null;
            var t = new Thread(() =>
            {
                try { action(); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new Exception("STA test failed", error);
        }

        [Fact]
        public void MainView_LoadsAndOptimizationComboUpdatesViewModel()
        {
            RunSta(() =>
            {
                string tempSettings = Path.Combine(Path.GetTempPath(), "easemep-ui-" + Guid.NewGuid() + ".json");
                var view = new MainView(new MainViewModel(), new SettingsStore(tempSettings))
                {
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000
                };
                view.Show();
                ComboBox[] combos = FindAll<ComboBox>(view).ToArray();
                Assert.Equal(2, combos.Length);

                ComboBox optimization = combos[1];
                optimization.SelectedIndex = 1; // "Shortest Length"
                Assert.True(MainViewModel.OptimizationShortest == view.ViewModel.SelectedOptimization,
                    $"idx={optimization.SelectedIndex} val={optimization.SelectedValue} item={optimization.SelectedItem} vm={view.ViewModel.SelectedOptimization} dc={(optimization.DataContext == view.ViewModel)} b={System.Windows.Data.BindingOperations.GetBindingExpression(optimization, ComboBox.SelectedValueProperty)?.Status}");

                ComboBox bends = combos[0];
                bends.SelectedIndex = 1;
                Assert.True(view.ViewModel.Allow45DegreeBends);
                view.Close();
                Assert.True(File.Exists(tempSettings)); // saved to the injected store, not %APPDATA%
                File.Delete(tempSettings);
            });
        }

        [Fact]
        public void RepickingEndpoint_InvalidatesReadyPreview()
        {
            var vm = new MainViewModel { IsStartPicked = true, IsEndPicked = true, IsPreviewReady = true };
            bool invalidated = false;
            vm.PreviewInvalidated += (s, e) => invalidated = true;

            vm.NotifyEndpointChanged();

            Assert.True(invalidated);
            Assert.False(vm.IsPreviewReady);
            Assert.False(vm.CanGenerate);
        }

        [Fact]
        public void EndpointError_BlocksPreviewAndGenerate()
        {
            var vm = new MainViewModel { IsStartPicked = true, IsEndPicked = true };
            Assert.True(vm.CanPreview);
            vm.EndpointError = "Discipline mismatch";
            Assert.False(vm.CanPreview);
            Assert.False(vm.CanGenerate);
        }

        [Fact]
        public void OldSettingsFile_KeepsDefaultsForNewFields()
        {
            string path = Path.Combine(Path.GetTempPath(), "easemep-settings-" + Guid.NewGuid() + ".json");
            try
            {
                // A settings file written by the previous version has none of the new fields.
                File.WriteAllText(path, "{\"ClearanceMarginMm\":80,\"Discipline\":\"Pipe\",\"IncludeCeilings\":false,\"IncludeColumns\":true,\"IncludeFraming\":true,\"IncludeWalls\":true,\"IsRectangular\":true,\"Optimization\":\"Shortest Length\",\"Theme\":\"Dark\"}");
                UserSettings s = new SettingsStore(path).Load();

                Assert.Equal(80, s.ClearanceMarginMm);
                Assert.Equal("Pipe", s.Discipline);
                Assert.True(s.IncludeExistingMep);
                Assert.True(s.IncludeKeepOutZones);
                Assert.True(s.IncludeLinks);
                Assert.True(s.SelectAfterGenerate);
                Assert.Equal(25.0, s.InsulationMm);
                Assert.False(s.SoftKeepOutZones);
                Assert.Equal(5.0, s.ZonePenalty);
                Assert.Equal(0.0, s.DesignFlowLps);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Settings_RoundTripThroughViewModel()
        {
            var vm = new MainViewModel();
            vm.SelectedAllowedBends = MainViewModel.Bends45And90;
            vm.InsulationMm = 40;
            vm.IncludeExistingMep = false;
            vm.SoftKeepOutZones = true;
            vm.ZonePenalty = 12;
            vm.DesignFlowLps = 450;

            var copy = new MainViewModel();
            copy.ApplySettings(vm.ToSettings());

            Assert.True(copy.Allow45DegreeBends);
            Assert.Equal(40, copy.InsulationMm);
            Assert.False(copy.IncludeExistingMep);
            Assert.True(copy.SoftKeepOutZones);
            Assert.Equal(12, copy.ZonePenalty);
            Assert.Equal(450, copy.DesignFlowLps);

            vm.ZonePenalty = -3;      // invalid input falls back to the default
            Assert.Equal(5.0, vm.ZonePenalty);
            vm.DesignFlowLps = double.NaN;
            Assert.Equal(0.0, vm.DesignFlowLps);
        }

        private static System.Collections.Generic.IEnumerable<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
        {
            foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
            {
                if (child is System.Windows.DependencyObject d)
                {
                    if (d is T match) yield return match;
                    foreach (T nested in FindAll<T>(d)) yield return nested;
                }
            }
        }
    }
}
