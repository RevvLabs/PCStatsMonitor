using System.ComponentModel;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public StatPanelViewModel Cpu     { get; } = new() { Title = "CPU",     Subtitle = "Detecting..." };
    public StatPanelViewModel Gpu     { get; } = new() { Title = "GPU",     Subtitle = "Detecting..." };
    public StatPanelViewModel Memory  { get; } = new() { Title = "MEMORY",  Subtitle = "System Memory" };
    public StatPanelViewModel Storage { get; } = new() { Title = "STORAGE", Subtitle = "System Drive" };

    private string _motherboardName = "Detecting...";
    public string MotherboardName
    {
        get => _motherboardName;
        private set => Set(ref _motherboardName, value);
    }

    public StorageCarouselViewModel StorageDrives { get; } = new();

    public void Apply(SensorSnapshot snap)
    {
        if (snap.Cpu.Model != "Unknown") Cpu.Subtitle = snap.Cpu.Model;
        if (snap.Gpu.Model != "Unknown") Gpu.Subtitle = snap.Gpu.Model;
        MotherboardName = snap.Motherboard.DisplayName;

        SnapshotFormatter.ApplyCpu(Cpu, snap);
        SnapshotFormatter.ApplyGpu(Gpu, snap);
        SnapshotFormatter.ApplyMemory(Memory, snap);
        StorageDrives.Apply(snap, Storage);
    }

    private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? prop = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }
}
