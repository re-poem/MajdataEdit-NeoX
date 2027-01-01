using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MajdataEdit_NeoX.Lang;
using MajdataEdit_NeoX.Models.Track;
using Avalonia.PropertyGrid.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.ViewModels;

internal sealed partial class CutViewModel : ObservableObject, IDisposable
{
    private CutAudioPreview? _preview;
    private bool _seeking;
    private bool _stopping;
    private bool _updatingOffset;

    public List<(double Time, string Name)> Markers { get; } = [];
    public ObservableCollection<string> MarkerLabels { get; } = [];

    [ObservableProperty] public partial string FileName { get; private set; } = "";
    [ObservableProperty] public partial TrackInfo? TrackInfo { get; private set; }
    [ObservableProperty] public partial string OffsetDisplay { get; private set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial decimal Bpm { get; set; } = 120;
    [ObservableProperty] public partial int Beats { get; set; } = 4;
    [ObservableProperty] public partial int BeatUnit { get; set; } = 4;
    [ObservableProperty] public partial int EmptyBars { get; set; } = 1;
    [ObservableProperty] public partial decimal Offset { get; set; }
    [ObservableProperty] public partial bool SnapEnabled { get; set; }
    [ObservableProperty] public partial double SongVolume { get; set; } = 0.8;
    [ObservableProperty] public partial double ClickVolume { get; set; } = 0.7;
    [ObservableProperty] public partial int SelectedMarkerIndex { get; set; } = -1;
    [ObservableProperty] public partial double Cursor { get; private set; }
    [ObservableProperty] public partial double Origin { get; private set; }
    [ObservableProperty] public partial double BeatDuration { get; private set; } = 0.5;
    [ObservableProperty] public partial bool SnapBeat { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<(double Time, string Name)> TimelineMarkers { get; private set; } = [];

    public string? SourcePath { get; private set; }
    public bool IsVideo { get; private set; }
    public double Duration => _preview?.Duration ?? 0;
    public bool HasSource => _preview is not null && SourcePath is not null;
    private double ETime => Markers.FirstOrDefault(x => x.Name == "E").Time;
    private double Lead => EmptyBars * Beats * BeatDuration;

    public CutViewModel() => Refresh();

    partial void OnBpmChanged(decimal value) => Refresh();
    partial void OnBeatsChanged(int value) => Refresh();
    partial void OnBeatUnitChanged(int value) => Refresh();
    partial void OnEmptyBarsChanged(int value) => Refresh();
    partial void OnSnapEnabledChanged(bool value) => Refresh();
    partial void OnOffsetChanged(decimal value)
    {
        if (_updatingOffset || _preview is null || !Markers.Any(x => x.Name == "E")) return;
        var next = (double)value + Lead;
        if (next < 0 || next >= Duration || Markers.Any(x => x.Name == "I" && x.Time < next))
        {
            Refresh();
            return;
        }
        Markers.RemoveAll(x => x.Name == "E");
        Markers.Add((next, "E"));
        Refresh();
    }

    public async Task LoadAsync(string? path)
    {
        if (path is null || !File.Exists(path)) return;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var video = extension is ".mp4" or ".mov" or ".webm" or ".mkv" or ".avi";
        if (!video && extension is not (".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a")) return;
        StatusText = LocalizationService.Default[LangKeys.Cut_Loading];
        var next = await Task.Run(() => new CutAudioPreview(path));
        try
        {
            var track = await Task.Run(next.CreateTrackInfo);
            if (_preview is not null) await _preview.StopAsync();
            _preview?.Dispose();
            _preview = next;
            SourcePath = path;
            IsVideo = video;
            TrackInfo = track;
            FileName = Path.GetFileName(path);
            Cursor = 0;
            Markers.Clear();
            Refresh();
            StatusText = "";
        }
        catch
        {
            if (!ReferenceEquals(_preview, next)) next.Dispose();
            throw;
        }
    }

    private void Refresh()
    {
        Markers.Sort((a, b) => a.Time.CompareTo(b.Time));
        MarkerLabels.Clear();
        foreach (var (time, name) in Markers)
            MarkerLabels.Add($"{name}  {TimeSpan.FromSeconds(time):mm\\:ss\\.fff}");
        BeatDuration = 60 / (double)Bpm * 4 / BeatUnit;
        Origin = ETime - Lead;
        SnapBeat = SnapEnabled && Markers.Any(x => x.Name == "E") && BeatDuration > 0;
        TimelineMarkers = [.. Markers];
        _updatingOffset = true;
        try { Offset = Markers.Any(x => x.Name == "E") ? (decimal)Origin : 0; }
        finally { _updatingOffset = false; }
        OffsetDisplay = Markers.Any(x => x.Name == "E")
            ? $"{LocalizationService.Default[LangKeys.Cut_OutputOffset]}: {Lead:F3}s"
            : LocalizationService.Default[LangKeys.Cut_NoE];
    }

    [RelayCommand]
    public void Seek(double position)
    {
        if (_preview is null) return;
        if (_preview.IsPlaying && !_seeking) _ = StopForSeekAsync();
        Cursor = Math.Clamp(position, 0, Duration);
    }

    private async Task StopForSeekAsync()
    {
        if (_preview is null) return;
        _seeking = true;
        try { await _preview.StopAsync(); }
        finally { _seeking = false; }
    }

    [RelayCommand]
    public void MarkE() => Mark("E");
    [RelayCommand]
    public void MarkI() => Mark("I");
    [RelayCommand]
    public void MarkO() => Mark("O");

    private void Mark(string kind)
    {
        if (_preview is null) return;
        if (kind == "E" && Markers.Any(x => x.Name == "I" && x.Time < Cursor)) return;
        if (kind == "E") Markers.RemoveAll(x => x.Name == "E");
        if (kind == "I" && (!Markers.Any(x => x.Name == "E") || Cursor < ETime ||
            Markers.Count(x => x.Name == "I") != Markers.Count(x => x.Name == "O") ||
            Markers.Any(x => x.Name == "O" && x.Time >= Cursor))) return;
        if (kind == "O" && (Markers.Count(x => x.Name == "I") != Markers.Count(x => x.Name == "O") + 1 ||
            Cursor <= Markers.Last(x => x.Name == "I").Time)) return;
        Markers.Add((Cursor, kind));
        Refresh();
    }

    [RelayCommand]
    public void RemoveMarker()
    {
        var index = SelectedMarkerIndex;
        if (index < 0 || index >= Markers.Count) return;
        var marker = Markers[index];
        if (marker.Name is "I" or "O")
        {
            var partner = marker.Name == "I" ? index + 1 : index - 1;
            if (partner >= 0 && partner < Markers.Count && Markers[partner].Name == (marker.Name == "I" ? "O" : "I"))
                Markers.RemoveAt(partner);
        }
        Markers.Remove(marker);
        SelectedMarkerIndex = -1;
        Refresh();
    }

    [RelayCommand]
    public async Task PlayAsync()
    {
        if (_preview is null) return;
        await _preview.PlayAsync(Cursor, Origin, BeatDuration, Beats, SongVolume, ClickVolume);
    }

    [RelayCommand]
    public async Task PauseAsync()
    {
        if (_preview is null || _stopping) return;
        _stopping = true;
        try
        {
            if (_preview.IsPlaying || _preview.NeedsCleanup) Cursor = _preview.Position;
            await _preview.StopAsync();
        }
        finally { _stopping = false; }
    }

    public Task TogglePlaybackAsync() => _preview is null || _stopping ? Task.CompletedTask :
        _preview.IsPlaying || _preview.NeedsCleanup ? PauseAsync() : PlayAsync();

    public void UpdatePlayback()
    {
        if (_preview is null || _seeking || _stopping) return;
        if (!_preview.IsPlaying)
        {
            if (_preview.NeedsCleanup) _ = PauseAsync();
            return;
        }
        Cursor = _preview.Position;
        if (Cursor >= Duration) _ = PauseAsync();
    }

    public bool CanExport => HasSource && Markers.Any(x => x.Name == "E") &&
        Markers.Count(x => x.Name == "I") == Markers.Count(x => x.Name == "O");

    public Task ExportAsync(string folder, CancellationToken token) => Task.Run(() =>
        CutExport.Export(SourcePath!, folder, IsVideo, Duration, ETime, (double)Bpm, Beats,
            BeatUnit, EmptyBars, [.. Markers], token), token);

    public void Dispose() => _preview?.Dispose();
}
