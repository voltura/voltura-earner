using System.Windows;

namespace VolturaEarner;

public partial class MainWindow
{
    private void TodaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        LiveView.SetShortLayout(e.NewSize.Height < 510);
    }
}
