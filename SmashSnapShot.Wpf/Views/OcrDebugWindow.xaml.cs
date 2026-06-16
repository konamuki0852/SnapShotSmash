using System.Collections.Generic;
using System.Windows;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Views;

public partial class OcrDebugWindow : Window
{
    public OcrDebugWindow(IReadOnlyList<OcrDebugImage> images)
    {
        InitializeComponent();
        Items.ItemsSource = images;
    }
}
