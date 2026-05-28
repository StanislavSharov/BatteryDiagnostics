using System.Collections.Specialized;
using System.Windows;
using BatteryDiagnostics.ViewModels;

namespace BatteryDiagnostics
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            DataContext = new MainViewModel();

            Loaded += (_, __) =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.RawLines.CollectionChanged += RawLines_CollectionChanged;
                }
            };

            Closing += (_, __) =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.RawLines.CollectionChanged -= RawLines_CollectionChanged;
                    vm.Shutdown();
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