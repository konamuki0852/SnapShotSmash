using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Views;

public partial class OcrDebugWindow : Window
{
    public OcrDebugWindow(IReadOnlyList<OcrDebugImage> images)
    {
        InitializeComponent();
        Items.ItemsSource = images;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
