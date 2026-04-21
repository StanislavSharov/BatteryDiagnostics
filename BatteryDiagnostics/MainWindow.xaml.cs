using System.Collections.Specialized;
using System.Windows;

namespace BatteryDiagnostics
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            DataContext = new BatteryDiagnostics.ViewModels.MainViewModel();
            // авто-скрол для Raw log (ListBox)
            Loaded += (_, __) =>
            {
                if (DataContext is BatteryDiagnostics.ViewModels.MainViewModel vm)
                {
                    vm.RawLines.CollectionChanged += RawLines_CollectionChanged;
                }
            };
        }

        private void RawLines_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (RawLogList.Items.Count > 0)
            {
                RawLogList.ScrollIntoView(RawLogList.Items[RawLogList.Items.Count - 1]);
            }
        }
    }
}