using Pixelwright.Core.Protection;
using Windows.Win32;

namespace Pixelwright.Agent;

static class Strings
{
    const int German = 0x07;
    static bool _german = (PInvoke.GetUserDefaultUILanguage() & 0x3FF) == German;

    public static void SetLanguage(string? language)
        => _german = language is null ? (PInvoke.GetUserDefaultUILanguage() & 0x3FF) == German : language == "de";

    static string T(string en, string de) => _german ? de : en;

    public static string BlackNow => T("Turn black now", "Jetzt schwarz schalten");
    public static string Pause => T("Pause", "Pausieren");
    public static string PauseHalfHour => T("30 minutes", "30 Minuten");
    public static string PauseHour => T("1 hour", "1 Stunde");
    public static string PauseUntilRestart => T("Until restart", "Bis zum Neustart");
    public static string Resume => T("Resume protection", "Schutz fortsetzen");
    public static string Settings => T("Settings…", "Einstellungen…");
    public static string ContinueSetup => T("Continue setup…", "Einrichtung fortsetzen…");
    public static string Exit => T("Exit", "Beenden");
    public static string SettingsMissing => T("The settings window is missing. Please install Pixelwright again.", "Das Einstellungsfenster fehlt. Bitte installiere Pixelwright neu.");
    public static string SetupPending => T("Setup not finished yet", "Einrichtung noch nicht abgeschlossen");
    public static string NewDisplay(string name) => T($"New display: {name}. If it is an OLED, click here to protect it.", $"Neuer Bildschirm: {name}. Ist es ein OLED, klicke hier, um ihn zu schützen.");
    public static string UpdateReady(string version) => T($"Version {version} is ready. Click here to install it; Windows will ask for an administrator.", $"Version {version} ist bereit. Klicke hier, um sie zu installieren. Windows fragt dabei nach Administratorrechten.");
    public static string UpdateOtherUser => T("The update has to wait: Pixelwright is running for another user who is signed in. Sign that user out first.", "Das Update muss warten: Pixelwright läuft noch bei einem anderen angemeldeten Benutzer. Melde ihn zuerst ab.");
    public static string HotkeyTaken => T("The hotkey is already used by another program.", "Das Tastenkürzel wird schon von einem anderen Programm verwendet.");
    public static string Status(Obstacle obstacle, string? detail) => obstacle switch
    {
        Obstacle.Off => T("Turned off", "Ausgeschaltet"),
        Obstacle.Paused => T("Paused", "Pausiert"),
        Obstacle.NoDisplay => T("No protected display connected", "Kein geschützter Bildschirm angeschlossen"),
        Obstacle.Remote => T("Resting during remote desktop", "Ruht während Remotedesktop"),
        Obstacle.Exception => T($"Exception: {detail}", $"Ausnahme: {detail}"),
        Obstacle.Video => T("Video is playing", "Video läuft"),
        Obstacle.KeptAwake => T("A program keeps the display on", "Ein Programm hält den Bildschirm an"),
        _ => T("Protection is active", "Schutz ist aktiv"),
    };
}
