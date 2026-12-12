using System.Windows;
using System.Windows.Controls;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>設定（SCR-19）。左の節を選ぶとその節まで移り、スクロールに合わせて選んでいる節を変える。</summary>
public partial class SettingsPageView : UserControl
{
    // スクロールで節を選び直しているあいだ（節へ移る処理を起こさない）
    private bool _syncingFromScroll;

    // 節へ移るためのスクロール先（そのスクロールでは選んだ節を変えない。下端の節で別の節に変わるのを防ぐ）
    private double? _scrollTarget;

    public SettingsPageView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SettingsPageViewModel oldVm)
            {
                oldVm.SectionRequested -= OnSectionRequested;
            }

            if (e.NewValue is SettingsPageViewModel newVm)
            {
                newVm.SectionRequested += OnSectionRequested;
            }
        };
    }

    private SettingsPageViewModel? ViewModel => DataContext as SettingsPageViewModel;

    private (SettingsSection Section, FrameworkElement Element)[] SectionElements =>
    [
        (SettingsSection.Detection, SecDetection),
        (SettingsSection.SaveAndNaming, SecSaveAndNaming),
        (SettingsSection.Schedule, SecSchedule),
        (SettingsSection.ShortDefaults, SecShortDefaults),
        (SettingsSection.YouTube, SecYouTube),
        (SettingsSection.Fighters, SecFighters),
        (SettingsSection.Other, SecOther),
    ];

    private void OnSectionRequested(object? sender, SettingsSection section)
    {
        if (_syncingFromScroll)
        {
            return;
        }

        var element = SectionElements.First(s => s.Section == section).Element;
        var top = Math.Min(element.TransformToAncestor(Sections).Transform(new Point(0, 0)).Y, Scroller.ScrollableHeight);
        _scrollTarget = Math.Abs(top - Scroller.VerticalOffset) < 1 ? null : top;
        Scroller.ScrollToVerticalOffset(top);
    }

    // いま画面の上端にある節を選んだ状態にする（最後の節は下端まで来たら選ぶ）
    private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ViewModel is not { } vm || e.VerticalChange == 0)
        {
            return;
        }

        if (_scrollTarget is { } target)
        {
            if (Math.Abs(Scroller.VerticalOffset - target) < 1)
            {
                _scrollTarget = null;
            }

            return;
        }

        var current = SettingsSection.Detection;
        if (Scroller.VerticalOffset >= Scroller.ScrollableHeight - 1)
        {
            current = SettingsSection.Other;
        }
        else
        {
            foreach (var (section, element) in SectionElements)
            {
                if (element.TransformToAncestor(Sections).Transform(new Point(0, 0)).Y <= Scroller.VerticalOffset + 40)
                {
                    current = section;
                }
            }
        }

        _syncingFromScroll = true;
        vm.SelectedSection = current;
        _syncingFromScroll = false;
    }

    // ---- キャラ名の認識（SCR-05・SCR-06） ----

    private void EditFighterMap_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FighterMapEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
        {
            ViewModel?.OnFighterMapSaved();
        }
    }

    private void ShowOcrImages_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        SafeAsync.Run(async () =>
        {
            if (await vm.BuildOcrCheckAsync() is { } report)
            {
                new OcrDebugWindow(report) { Owner = Window.GetWindow(this) }.Show();
            }
        }, "SettingsPageView.ShowOcrImages_Click");
    }
}
