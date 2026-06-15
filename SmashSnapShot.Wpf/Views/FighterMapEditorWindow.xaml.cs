using System.Windows;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

public partial class FighterMapEditorWindow : Window
{
    public FighterMapEditorWindow()
    {
        InitializeComponent();
        DataContext = new FighterMapEditorViewModel();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ((FighterMapEditorViewModel)DataContext).Persist();
        DialogResult = true;
        Close();
    }
}
