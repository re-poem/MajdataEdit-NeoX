using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.PropertyGrid.Services;
using Avalonia.Threading;
using MajdataEdit_NeoX.Lang;
using MajdataEdit_NeoX.Types;
using MajdataEdit_NeoX.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Views;

public partial class CutWindow : Window
{
    private readonly CutViewModel _viewModel = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private bool _spaceHeld;

    public CutWindow(Func<IStorageFolder, decimal, int, int, int, Task>? createChart)
    {
        InitializeComponent();
        DataContext = _viewModel;
        CreateChartAsync = createChart;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, Dropped);
        AddHandler(DragDrop.DragEnterEvent, (_, e) => DropMask.IsVisible = AcceptsFile(e));
        AddHandler(DragDrop.DragLeaveEvent, (_, e) =>
        {
            if (!Bounds.Contains(e.GetPosition(this))) DropMask.IsVisible = false;
        });
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnPreviewKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _spaceHeld = false;
        _timer.Tick += (_, _) => _viewModel.UpdatePlayback();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => { _timer.Stop(); _viewModel.Dispose(); };
    }

    private Func<IStorageFolder, decimal, int, int, int, Task>? CreateChartAsync { get; }

    private static bool AcceptsFile(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().Take(2).Count() == 1;

    private void DragOver(object? sender, DragEventArgs e)
    {
        DropMask.IsVisible = AcceptsFile(e);
        e.DragEffects = DropMask.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void Dropped(object? sender, DragEventArgs e)
    {
        DropMask.IsVisible = false;
        var file = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().SingleOrDefault();
        if (file is not null) await LoadAsync(file.TryGetLocalPath());
    }

    private async void ImportClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = LocalizationService.Default[LangKeys.Cut_Import]
        });
        if (files.Count > 0) await LoadAsync(files[0].TryGetLocalPath());
    }

    private async Task LoadAsync(string? path)
    {
        try
        {
            await _viewModel.LoadAsync(path);
            if (_viewModel.TrackInfo is { } track)
                Timeline.ZoomLevel = Math.Max(0.45f, Math.Min(10, (float)track.Length));
        }
        catch (Exception ex) { await ErrorAsync(ex.Message); }
    }

    private async void ExportClick(object? sender, RoutedEventArgs e)
    {
        if (!_viewModel.HasSource) return;
        if (!_viewModel.CanExport)
        {
            await ErrorAsync(LocalizationService.Default[LangKeys.Cut_InvalidMarkers]);
            return;
        }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = LocalizationService.Default[LangKeys.Cut_Export] });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder) return;
        if ((File.Exists(Path.Combine(folder, "track.mp3")) || (_viewModel.IsVideo && File.Exists(Path.Combine(folder, "pv.mp4")))) &&
            !await MessageBox.ConfirmAsync(LocalizationService.Default[LangKeys.Cut_Overwrite],
                LocalizationService.Default[LangKeys.Cut_Export])) return;
        try
        {
            await _viewModel.PauseAsync();
            _viewModel.StatusText = LocalizationService.Default[LangKeys.Cut_Exporting];
            await MessageBox.RunWithProgressAsync(
                LocalizationService.Default[LangKeys.Cut_Export],
                LocalizationService.Default[LangKeys.Cut_Exporting],
                (_, token) => _viewModel.ExportAsync(folder, token));
            _viewModel.StatusText = LocalizationService.Default[LangKeys.Cut_Done];
            if (CreateChartAsync is { } createChart)
                await createChart(folders[0], _viewModel.Bpm, _viewModel.Beats, _viewModel.BeatUnit, _viewModel.EmptyBars);
        }
        catch (OperationCanceledException) { _viewModel.StatusText = ""; }
        catch (Exception ex) { await ErrorAsync(ex.Message); }
    }

    private async Task ErrorAsync(string detail)
    {
        _viewModel.StatusText = detail;
        await MessageBox.ShowAsync(detail, LocalizationService.Default[LangKeys.Status_Error]);
    }

    private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Space)
        {
            e.Handled = true;
            if (_spaceHeld) return;
            _spaceHeld = true;
            try { await _viewModel.TogglePlaybackAsync(); }
            catch (Exception ex) { await ErrorAsync(ex.Message); }
            return;
        }
        switch (e.Key)
        {
            case Key.E: _viewModel.MarkE(); break;
            case Key.I: _viewModel.MarkI(); break;
            case Key.O: _viewModel.MarkO(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnPreviewKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space) _spaceHeld = false;
    }
}
