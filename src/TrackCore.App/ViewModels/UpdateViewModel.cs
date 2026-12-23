using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;

namespace TrackCore.App.ViewModels;

/// <summary>Knopf „Nach Updates suchen“ in der Kopfzeile: ein Klick sucht, lädt, tauscht aus und startet neu.</summary>
public sealed partial class UpdateViewModel(MainWindowViewModel owner) : ViewModelBase
{
    private const string Idle = "Nach Updates suchen";

    /// <summary>Für Tests ersetzbar.</summary>
    internal AppUpdater Updater { get; set; } = new();

    /// <summary>Austausch starten und TrackCore schließen. Für Tests ersetzbar.</summary>
    internal Action<AppUpdater, string> Restart { get; set; } = (updater, program) =>
    {
        updater.StartSwap(program);
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown();
    };

    /// <summary>Beschriftung des Knopfs, während des Downloads mit Fortschritt.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = Idle;

    [RelayCommand]
    private async Task UpdateAsync()
    {
        try
        {
            if (Blocked() is { } reason)
            {
                owner.Notice = reason;
                return;
            }

            Text = "Suche läuft …";
            if (await Updater.CheckAsync() is not { } update)
            {
                owner.Notice = $"Du hast die neueste Version ({AppUpdater.Current}).";
                return;
            }

            owner.Notice = $"Version {update.Version} wird geladen. Danach startet TrackCore von selbst neu, deine Daten in „{AppFolders.Root}“ bleiben unverändert.";
            var program = await Updater.DownloadAsync(update, new Progress<int>(p => Text = $"Update lädt … {p} %"));
            if (Blocked() is { } late)
            {
                owner.Notice = late;
                return;
            }

            AppLog.Info($"Update von {AppUpdater.Current} auf {update.Version}: Neustart");
            Restart(Updater, program);
        }
        catch (Exception ex) when (AppUpdater.Explain(ex) is not null)
        {
            AppLog.Error("Update", ex);
            owner.Notice = AppUpdater.Explain(ex);
        }
        finally
        {
            Text = Idle;
        }
    }

    /// <summary>Am echten Fahrzeug bricht kein Neustart die Verbindung ab.</summary>
    private string? Blocked() => owner.State.IsLiveVehicle
        ? "Trenne zuerst die Verbindung zum Fahrzeug, dann klicke noch einmal auf „Nach Updates suchen“."
        : Updater.Obstacle();
}
