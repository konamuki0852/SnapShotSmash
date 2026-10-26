using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>取り込み結果の確認（SCR-15）。カードのクリックでプレビューを開き、帯で選んだ試合のカードへ移る。</summary>
public partial class ReviewPageView : UserControl
{
    private ReviewPageViewModel? _viewModel;

    public ReviewPageView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ReviewPageViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as ReviewPageViewModel);
    }

    private void Attach(ReviewPageViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.PreviewRequested -= OnPreviewRequested;
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = viewModel;
        if (_viewModel is not null)
        {
            _viewModel.PreviewRequested += OnPreviewRequested;
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnPreviewRequested(object? sender, ReviewSegmentViewModel segment)
    {
        if (_viewModel?.Analysis.Recording.Path is not { } path)
        {
            return;
        }

        var title = $"{segment.NumberText} {segment.OpponentLabel}（{_viewModel.FileName}）";
        new MatchPreviewWindow(path, segment.Segment.StartSec, segment.Segment.EndSec, title) { Owner = Window.GetWindow(this) }.Show();
    }

    // 帯で選んだ試合のカードを見える位置へ
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ReviewPageViewModel.FocusedSegment) || _viewModel?.FocusedSegment is not { } segment)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (Cards.ItemContainerGenerator.ContainerFromItem(segment) is FrameworkElement card)
            {
                card.BringIntoView();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // 勝敗のピル: クリックで選択肢のメニューを出す
    private void OutcomePill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.DataContext = button.DataContext;
            menu.IsOpen = true;
        }
    }
}
