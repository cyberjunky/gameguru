using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

/// <summary>One process in the list; updated in place so the selection stays.</summary>
public sealed partial class ProcRow(int pid, string name) : INotifyPropertyChanged
{
    public int Pid { get; } = pid;
    public string Name { get; } = name;
    public double Cpu { get; private set; }
    public double Ram { get; private set; }
    public double Disk { get; private set; }
    public double Gpu { get; private set; }
    public double Vram { get; private set; }
    public double Shared { get; private set; }
    public string Note { get; private set; } = "";

    public string CpuText => Cpu.ToString("0.0");
    public string RamText => Ram.ToString("0");
    public string DiskText => Disk.ToString("0.00");
    public string GpuText => double.IsNaN(Gpu) ? "–" : Gpu.ToString("0.0");
    public string VramText => double.IsNaN(Vram) ? "–" : Vram.ToString("0");
    public string SharedText => double.IsNaN(Shared) ? "–" : Shared.ToString("0");

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(ProcInfo p, string note)
    {
        Cpu = Math.Round(p.CpuPct, 1);
        Ram = p.RamMB;
        Disk = p.DiskMBs;
        Gpu = p.GpuPct;
        Vram = p.VramMB;
        Shared = p.SharedMB;
        Note = note;
        Changed(null);   // all properties
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed partial class ProcessesPage : Page
{
    private readonly Engine _engine = App.Current.Engine;
    private readonly ObservableCollection<ProcRow> _rows = [];
    private readonly Dictionary<int, ProcRow> _byPid = [];
    private readonly HashSet<string> _hogNames;
    private string _sort = "Cpu";
    private bool _descending = true;
    private int _tick;

    public ProcessesPage()
    {
        InitializeComponent();
        _hogNames = new HashSet<string>(_engine.Settings.AppsToClose, StringComparer.OrdinalIgnoreCase);
        List.ItemsSource = _rows;
        Loaded += (_, _) => { _engine.Tick += OnTick; Refresh(); };
        Unloaded += (_, _) => _engine.Tick -= OnTick;
    }

    private void OnTick(TickData d)
    {
        if (++_tick % 2 == 0 && PauseButton.IsChecked != true) Refresh();
    }

    private void Refresh()
    {
        var seen = new HashSet<int>();
        int? game = _engine.GamePid;
        foreach (var p in _engine.Monitor.Processes)
        {
            if (p.Name is "Idle" or "System Idle Process") continue;
            seen.Add(p.Pid);
            if (!_byPid.TryGetValue(p.Pid, out var row))
            {
                row = new ProcRow(p.Pid, p.Name);
                _byPid[p.Pid] = row;
                _rows.Add(row);
            }
            row.Update(p, p.Pid == game ? "The game"
                : _hogNames.Contains(p.Name) ? "Background app (gaming mode closes it)"
                : p.SharedMB > 500 ? "Graphics data spilling into RAM"
                : p.VramMB > 500 ? "Uses a lot of graphics memory"
                : "");
        }
        foreach (int pid in _byPid.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _rows.Remove(_byPid[pid]);
            _byPid.Remove(pid);
        }
        Sort();
        CountText.Text = $"{_rows.Count} processes · sorted by {_sort.ToLowerInvariant()}" +
                         (_engine.Settings.SensorPolling ? "" : " · GPU columns need 'Read hardware sensors' (Settings)");
    }

    /// <summary>Moves rows into order instead of replacing the list, so the selection and scroll position stay.</summary>
    private void Sort()
    {
        Func<ProcRow, IComparable> key = _sort switch
        {
            "Name" => r => r.Name.ToLowerInvariant(),
            "Pid" => r => r.Pid,
            "Ram" => r => r.Ram,
            "Disk" => r => r.Disk,
            "Gpu" => r => double.IsNaN(r.Gpu) ? -1 : r.Gpu,
            "Vram" => r => double.IsNaN(r.Vram) ? -1 : r.Vram,
            "Shared" => r => double.IsNaN(r.Shared) ? -1 : r.Shared,
            _ => r => r.Cpu,
        };
        var ordered = (_descending ? _rows.OrderByDescending(key) : _rows.OrderBy(key)).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            int at = _rows.IndexOf(ordered[i]);
            if (at != i) _rows.Move(at, i);
        }
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        string column = (string)((Button)sender).Tag;
        _descending = column == _sort ? !_descending : column is not ("Name" or "Pid");
        _sort = column;
        Sort();
    }

    private async void OnEndProcess(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ProcRow r) return;
        if (!await Ui.ConfirmAsync($"End {r.Name}?", $"Process {r.Pid} is ended right away. Unsaved work in it is lost.", "End process", destructive: true)) return;
        try
        {
            using var p = Process.GetProcessById(r.Pid);
            p.Kill(true);
        }
        catch (Exception ex) { App.Current.MainWindow?.ShowError($"{r.Name} could not be ended", ex.Message); }
    }
}
