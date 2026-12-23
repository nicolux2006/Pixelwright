using System.Globalization;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Protection;

namespace Pixelwright.Settings;

/// <summary>All texts of the window. Pages are created again after a language change.</summary>
public static class S
{
    static readonly bool WindowsIsGerman = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "de" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    public static bool German { get; private set; } = WindowsIsGerman;
    public static void SetLanguage(string? language) => German = language is null ? WindowsIsGerman : language == "de";
    static string T(string en, string de) => German ? de : en;

    public static string OnLabel => T("On", "Ein");
    public static string OffLabel => T("Off", "Aus");

    // Navigation
    public static string Overview => T("Overview", "Übersicht");
    public static string Protection => T("Protection", "Schutz");
    public static string Displays => T("Displays", "Bildschirme");
    public static string Exceptions => T("Exceptions", "Ausnahmen");
    public static string Tips => T("Recommendations", "Empfehlungen");
    public static string General => T("General", "Allgemein");
    public static string Info => T("About", "Info");

    // Overview
    public static string Status(PipeState s) => s switch
    {
        { Stage: Stage.Dim } => T("Dimmed right now", "Gerade abgedunkelt"),
        { Stage: Stage.Black } => T("Black right now", "Gerade schwarz"),
        _ => s.Obstacle switch
        {
            Obstacle.Off => T("Protection is turned off", "Der Schutz ist ausgeschaltet"),
            Obstacle.Paused => T("Protection is paused", "Der Schutz ist pausiert"),
            Obstacle.NoDisplay or Obstacle.Remote or Obstacle.Locked or Obstacle.Exception => T("Protection is resting", "Der Schutz ruht gerade"),
            Obstacle.Video or Obstacle.KeptAwake => T("Protection is waiting", "Der Schutz wartet"),
            _ => T("Protection is active", "Der Schutz ist aktiv"),
        },
    };
    public static string Reason(PipeState s) => s.Obstacle switch
    {
        Obstacle.Off => T("Your displays never turn black by themselves.", "Deine Bildschirme werden nicht von selbst schwarz."),
        Obstacle.Paused when s.PausedUntil is { } until => T($"Until {until.LocalDateTime:t}", $"Bis {until.LocalDateTime:t} Uhr"),
        Obstacle.Paused => T("Until Pixelwright starts again", "Bis Pixelwright neu startet"),
        Obstacle.NoDisplay => T("None of the connected displays is selected. You can change this under Displays.", "Keiner der angeschlossenen Bildschirme ist ausgewählt. Das änderst du unter „Bildschirme“."),
        Obstacle.Remote => T("This computer is being used through Remote Desktop.", "Dieser Computer wird gerade über Remotedesktop benutzt."),
        Obstacle.Locked => T("The computer is locked.", "Der Computer ist gesperrt."),
        Obstacle.Exception => T($"{s.ObstacleDetail} is on your list of exceptions.", $"{s.ObstacleDetail} steht auf deiner Ausnahmeliste."),
        Obstacle.Video => T("A video was playing at the last check.", "Bei der letzten Prüfung lief ein Video."),
        Obstacle.KeptAwake => T("A program asks Windows to keep the display on. Pixelwright waits for a limited time.", "Ein Programm bittet Windows, den Bildschirm anzulassen. Pixelwright wartet nur begrenzte Zeit."),
        _ => Plan(s.Settings.Protection),
    };
    static string Plan(ProtectionOptions o) => (o.DimEnabled && !(o.BlackEnabled && o.BlackSeconds <= o.DimSeconds), o.BlackEnabled) switch
    {
        (true, true) => T($"Without input: dimmed after {Duration(o.DimSeconds)}, black after {Duration(o.BlackSeconds)}.", $"Ohne Eingabe: nach {Duration(o.DimSeconds)} abgedunkelt, nach {Duration(o.BlackSeconds)} schwarz."),
        (true, false) => T($"Without input: dimmed after {Duration(o.DimSeconds)}.", $"Ohne Eingabe: nach {Duration(o.DimSeconds)} abgedunkelt."),
        (false, true) => T($"Without input: black after {Duration(o.BlackSeconds)}.", $"Ohne Eingabe: nach {Duration(o.BlackSeconds)} schwarz."),
        _ => T("Dimming and black are both turned off.", "Abdunkeln und Schwarzschalten sind beide ausgeschaltet."),
    };
    public static string BlackNow => T("Turn black now", "Jetzt schwarz schalten");
    public static string BlackNowHint => T("Any key or mouse movement brings the picture back.", "Jede Taste oder Mausbewegung holt das Bild zurück.");
    public static string BlackNowButton => T("Turn black", "Schwarz schalten");
    public static string PauseTitle => T("Pause protection", "Schutz pausieren");
    public static string PauseHint => T("Useful for a presentation, for example.", "Praktisch zum Beispiel für eine Präsentation.");
    public static string Pause => T("Pause", "Pausieren");
    public static string PauseHalfHour => T("For 30 minutes", "Für 30 Minuten");
    public static string PauseHour => T("For 1 hour", "Für 1 Stunde");
    public static string PauseUntilRestart => T("Until restart", "Bis zum Neustart");
    public static string Resume => T("Resume", "Fortsetzen");
    public static string ProtectedTime => T("Time your displays were black", "So lange waren deine Bildschirme schwarz");
    public static string Today => T("Today", "Heute");
    public static string Total => T("Total", "Insgesamt");
    public static string Honest => T("Pixelwright lowers the risk of burn-in. It cannot rule it out and cannot undo existing burn-in.",
        "Pixelwright senkt das Risiko, dass sich etwas einbrennt. Ausschließen kann es das nicht, und bereits Eingebranntes macht es nicht rückgängig.");

    // Protection
    public static string Dimming => T("Dimming", "Abdunkeln");
    public static string DimEnabled => T("Dim before turning black", "Vor dem Schwarzschalten abdunkeln");
    public static string DimAfter => T("Dim after", "Abdunkeln nach");
    public static string DimBrightness => T("Remaining brightness", "Verbleibende Helligkeit");
    public static string Black => T("Black", "Schwarz");
    public static string BlackEnabled => T("Turn black when idle", "Bei Inaktivität schwarz schalten");
    public static string BlackEnabledHint => T("Your computer keeps working behind it.", "Dein Computer arbeitet dahinter weiter.");
    public static string BlackAfter => T("Black after", "Schwarz nach");
    public static string OrderNote => T("The display turns black before it would be dimmed, so dimming is skipped.", "Der Bildschirm wird schwarz, bevor er abgedunkelt würde. Das Abdunkeln entfällt.");
    public static string BatteryTimes => T("Other times on battery", "Andere Zeiten im Akkubetrieb");
    public static string Locking => T("Locking", "Sperren");
    public static string LockOnBlack => T("Also lock when turning black", "Beim Schwarzschalten auch sperren");
    public static string LockOnBlackHint => T("The lock screen cannot be turned black. It stays visible until Windows turns the display off.",
        "Der Sperrbildschirm lässt sich nicht schwarz schalten. Er bleibt sichtbar, bis Windows den Bildschirm ausschaltet.");
    public static string NotLocked => T("Black does not mean locked. Anyone who moves the mouse sees your desktop.",
        "Schwarz ist nicht gesperrt. Wer die Maus bewegt, sieht deinen Desktop.");
    public static string Taskbar => T("Taskbar", "Taskleiste");
    public static string TaskbarEnabled => T("Dim the taskbar", "Taskleiste abdunkeln");
    public static string TaskbarEnabledHint => T("It turns bright again as soon as the pointer gets near.", "Sie wird wieder hell, sobald der Mauszeiger in die Nähe kommt.");
    public static string TaskbarDimming => T("How much darker", "Wie viel dunkler");
    public static string TaskbarAfter => T("Dim after", "Abdunkeln nach");
    public static string Videos => "Videos";
    public static string MaxHold => T("Wait for programs at most", "Höchstens auf Programme warten");
    public static string MaxHoldHint => T("Some programs keep the display on although nothing moves. After this time it turns dark anyway. A running video is recognised by its picture.",
        "Manche Programme halten den Bildschirm an, obwohl sich nichts bewegt. Nach dieser Zeit wird es trotzdem dunkel. Ein laufendes Video erkennt Pixelwright am Bild.");
    public static string More => T("More", "Weiteres");
    public static string HotkeyTitle => T("Hotkey for “Turn black now”", "Tastenkürzel für „Jetzt schwarz schalten“");
    public static string HotkeyHint => T("Works in every program.", "Funktioniert in jedem Programm.");
    public static string HotkeyTaken => T("Another program already uses this hotkey. Please choose another one.", "Dieses Tastenkürzel benutzt schon ein anderes Programm. Bitte wähle ein anderes.");
    public static string HotkeyNone => T("Set hotkey", "Festlegen");
    public static string HotkeyPress => T("Press keys… (Esc cancels)", "Tasten drücken… (Esc bricht ab)");
    public static string HotkeyInvalid => T("Add Ctrl, Alt or Win (Esc cancels)", "Mit Strg, Alt oder Win (Esc bricht ab)");
    public static string Remove => T("Remove", "Entfernen");
    public static string KeyControl => T("Ctrl", "Strg");
    public static string KeyShift => T("Shift", "Umschalt");
    public static string Preview => T("Preview", "Vorschau");
    public static string PreviewHint => T("Dims, turns black and ends after a few seconds. Any input ends it earlier.", "Dunkelt ab, wird schwarz und endet nach ein paar Sekunden. Jede Eingabe beendet sie früher.");
    public static string PreviewNoDisplay => T("Select a connected display first.", "Wähle zuerst einen angeschlossenen Bildschirm aus.");
    public static string Show => T("Show", "Anzeigen");
    public static string Reset => T("Reset protection settings", "Schutz-Einstellungen zurücksetzen");
    public static string ResetHint => T("Displays, exceptions and the hotkey stay as they are.", "Bildschirme, Ausnahmen und Tastenkürzel bleiben erhalten.");
    public static string ResetButton => T("Reset", "Zurücksetzen");
    public static string ResetConfirm => T("Reset everything on this page?", "Alles auf dieser Seite zurücksetzen?");

    public static string Duration(int seconds) => seconds switch
    {
        >= 3600 when seconds % 3600 == 0 => seconds == 3600 ? T("1 hour", "1 Stunde") : T($"{seconds / 3600} hours", $"{seconds / 3600} Stunden"),
        >= 60 when seconds % 60 == 0 => seconds == 60 ? T("1 minute", "1 Minute") : T($"{seconds / 60} minutes", $"{seconds / 60} Minuten"),
        _ => seconds == 1 ? T("1 second", "1 Sekunde") : T($"{seconds} seconds", $"{seconds} Sekunden"),
    };
    public static string Span(double seconds)
    {
        var minutes = (long)(seconds / 60);
        if (minutes == 0) return seconds < 1 ? T("0 min", "0 Min.") : T("under 1 min", "unter 1 Min.");
        return minutes < 60 ? T($"{minutes} min", $"{minutes} Min.") : T($"{minutes / 60} h {minutes % 60} min", $"{minutes / 60} Std. {minutes % 60} Min.");
    }

    // Displays
    public static string DisplaysHint => T("Select the displays that have an OLED panel. Windows cannot reliably tell which ones do.",
        "Wähle die Bildschirme aus, die ein OLED-Panel haben. Windows kann das nicht zuverlässig erkennen.");
    public static string BuiltInName => T("Built-in display", "Eingebauter Bildschirm");
    public static string UnnamedDisplay => T("Display", "Bildschirm");
    public static string DisplayLine(DisplayState d) => d.Connected
        ? T($"Number {d.Number}, {d.Width} × {d.Height}{(d.BuiltIn ? ", built in" : "")}", $"Nummer {d.Number}, {d.Width} × {d.Height}{(d.BuiltIn ? ", eingebaut" : "")}")
        : T($"Not connected{(d.BuiltIn ? ", built in" : "")}", $"Nicht angeschlossen{(d.BuiltIn ? ", eingebaut" : "")}");
    public static string Forget => T("Forget", "Vergessen");
    public static string Identify => T("Identify", "Identifizieren");
    public static string IdentifyHint => T("Shows the number on every display for a few seconds.", "Zeigt auf jedem Bildschirm für ein paar Sekunden seine Nummer.");
    public static string BuiltInMissing => T("If this is a laptop: its built-in display is off right now. It will appear here when it turns on, and is then selected automatically.",
        "Falls das ein Notebook ist: Der eingebaute Bildschirm ist gerade aus. Er erscheint hier, sobald er angeht, und ist dann automatisch ausgewählt.");

    // Exceptions
    public static string ExceptionsHint => T("While one of these programs is in front, nothing is dimmed or turned black, not even the taskbar.",
        "Solange eines dieser Programme im Vordergrund ist, wird nichts abgedunkelt oder schwarz, auch nicht die Taskleiste.");
    public static string AddProgram => T("Add program", "Programm hinzufügen");
    public static string AddProgramHint => T("Choose or type a program", "Programm auswählen oder eintippen");
    public static string Add => T("Add", "Hinzufügen");
    public static string Browse => T("Browse…", "Durchsuchen…");
    public static string NoExceptions => T("No exceptions yet", "Noch keine Ausnahmen");
    public static string InvalidProgram => T("This is not a valid program name.", "Das ist kein gültiger Programmname.");

    // Recommendations
    public static string TipsHint => T("These Windows settings also spare an OLED. Pixelwright only shows them and changes nothing.",
        "Auch diese Windows-Einstellungen schonen ein OLED. Pixelwright zeigt sie nur an und verändert nichts.");
    public static string DarkMode => T("Dark mode", "Dunkler Modus");
    public static string DarkModeState(bool apps, bool windows) => (apps, windows) switch
    {
        (true, true) => T("On for Windows and apps", "Für Windows und Apps eingeschaltet"),
        (true, false) => T("On for apps only. Taskbar and Start are light.", "Nur für Apps eingeschaltet. Taskleiste und Start sind hell."),
        (false, true) => T("On for Windows only. Apps are light.", "Nur für Windows eingeschaltet. Apps sind hell."),
        _ => T("Off. Bright areas light up most of the time.", "Aus. Helle Flächen leuchten die meiste Zeit."),
    };
    public static string AutoHide => T("Hide the taskbar automatically", "Taskleiste automatisch ausblenden");
    public static string AutoHideState(bool on) => on ? T("On", "Eingeschaltet") : T("Off. The taskbar always shows the same picture in the same place.", "Aus. Die Taskleiste zeigt immer dasselbe Bild an derselben Stelle.");
    public static string Wallpaper => T("Dark wallpaper", "Dunkler Hintergrund");
    public static string WallpaperState(int? brightness) => brightness switch
    {
        null => T("Could not be determined", "Konnte nicht ermittelt werden"),
        <= 25 => T($"Your wallpaper is dark (average brightness {brightness} %).", $"Dein Hintergrund ist dunkel (mittlere Helligkeit {brightness} %)."),
        _ => T($"Your wallpaper is rather bright (average brightness {brightness} %).", $"Dein Hintergrund ist eher hell (mittlere Helligkeit {brightness} %)."),
    };
    public static string OpenWindows => T("Open in Windows", "In Windows öffnen");

    // General
    public static string Autostart => T("Start with Windows", "Mit Windows starten");
    public static string AutostartHint => T("So your displays are protected right after you sign in.", "Damit deine Bildschirme gleich nach der Anmeldung geschützt sind.");
    public static string Notifications => T("Notifications", "Benachrichtigungen");
    public static string NotificationsHint => T("For example when a new display is connected", "Zum Beispiel wenn ein neuer Bildschirm angeschlossen wird");
    public static string Language => T("Language", "Sprache");
    public static string LanguageWindows => T("Same as Windows", "Wie Windows");

    public static string Theme => T("Appearance", "Design");
    public static string ThemeHint => T("Settings window and menu", "Einstellungsfenster und Menü");
    public static string ThemeLight => T("Light", "Hell");
    public static string ThemeDark => T("Dark", "Dunkel");
    public static string AutoUpdateShort => T("Update automatically", "Automatisch aktualisieren");

    // About
    public static string UpdateTitle => T("Check for updates", "Nach Updates suchen");
    public static string UpdateState(PipeState s) => s.Update switch
    {
        UpdatePhase.Checking => T("Checking and downloading…", "Wird gesucht und heruntergeladen…"),
        UpdatePhase.UpToDate => T("Pixelwright is up to date", "Pixelwright ist aktuell"),
        UpdatePhase.Ready => T($"Version {s.UpdateVersion} is ready to install. Pixelwright restarts for this.", $"Version {s.UpdateVersion} ist bereit zur Installation. Pixelwright startet dafür neu."),
        UpdatePhase.Installing => T($"Installing version {s.UpdateVersion}…", $"Version {s.UpdateVersion} wird installiert…"),
        UpdatePhase.RolledBack => T($"Version {s.UpdateVersion} did not start. The previous version was restored.", $"Version {s.UpdateVersion} ließ sich nicht starten. Die vorige Version wurde wiederhergestellt."),
        UpdatePhase.OtherUser => T("Pixelwright is running for another user who is signed in. Sign that user out and try again.", "Pixelwright läuft noch bei einem anderen angemeldeten Benutzer. Melde ihn ab und versuche es erneut."),
        UpdatePhase.Failed => T("That did not work. Details are in the log.", "Das hat nicht geklappt. Details stehen im Protokoll."),
        _ => T("Asks GitHub for a new version", "Fragt bei GitHub nach einer neuen Version"),
    };
    public static string AutoUpdateForAll => T("Asks GitHub once a day for a new version. Pixelwright is installed for all users, so Windows asks for an administrator before every installation.",
        "Fragt einmal am Tag bei GitHub nach einer neuen Version. Pixelwright ist für alle Benutzer installiert, deshalb fragt Windows vor jeder Installation nach Administratorrechten.");
    public static string CheckNow => T("Check now", "Jetzt suchen");
    public static string InstallNow => T("Install now", "Jetzt installieren");
    public static string TryAgain => T("Try again", "Erneut versuchen");
    public static string AutoUpdate => T("Download and install updates automatically", "Updates automatisch herunterladen und installieren");
    public static string AutoUpdateHint => T("Asks GitHub once a day for a new version. This is the only time Pixelwright uses the internet by itself.",
        "Fragt einmal am Tag bei GitHub nach einer neuen Version. Nur dafür geht Pixelwright von selbst ins Internet.");
    public static string Version(string v) => $"Version {v}";
    public static string Tagline => T("Goes easy on OLED displays", "Schont OLED-Bildschirme");
    public static string ShowSetup => T("Show setup again", "Einrichtung erneut anzeigen");
    public static string OpenLog => T("Open log", "Protokoll öffnen");
    public static string Open => T("Open", "Öffnen");
    public static string SourceCode => T("Source code on GitHub", "Quellcode auf GitHub");
    public static string Contact => T("Contact", "Kontakt");

    // Setup
    public static string StepOf(int n, int of) => T($"Step {n} of {of}", $"Schritt {n} von {of}");
    public static string Skip => T("Skip", "Überspringen");
    public static string Back => T("Back", "Zurück");
    public static string Next => T("Next", "Weiter");
    public static string Finish => T("Finish", "Fertig");
    public static string WelcomeTitle => T("Welcome to Pixelwright", "Willkommen bei Pixelwright");
    public static string WelcomeText => T("When you leave your computer alone, Pixelwright turns the display completely black. An OLED pixel that shows black is off and does not wear.",
        "Wenn du deinen Computer in Ruhe lässt, schaltet Pixelwright den Bildschirm ganz schwarz. Ein OLED-Pixel, das Schwarz zeigt, ist aus und nutzt sich nicht ab.");
    public static string WelcomeWork => T("Your computer keeps working: downloads, renderings and music go on.", "Dein Computer arbeitet weiter: Downloads, Berechnungen und Musik laufen durch.");
    public static string WelcomeWake => T("Any key or mouse movement brings the picture back at once.", "Jede Taste oder Mausbewegung holt das Bild sofort zurück.");
    public static string WelcomeLocal => T("Everything stays on your computer. No account, no statistics sent anywhere.", "Alles bleibt auf deinem Computer. Kein Konto, keine Datensammlung.");
    public static string DisplaysTitle => T("Your displays", "Deine Bildschirme");
    public static string ProtectionTitle => T("Protection", "Schutz");
    public static string BackgroundTitle => T("In the background", "Im Hintergrund");
    public static string DoneTitle => T("All set", "Alles bereit");
    public static string DoneTray => T("Pixelwright sits next to the clock. Double-click the icon for the settings, right-click it for “Turn black now” and “Pause”. Windows may hide the icon behind the small arrow.",
        "Pixelwright sitzt neben der Uhr. Doppelklick auf das Symbol öffnet die Einstellungen, Rechtsklick zeigt „Jetzt schwarz schalten“ und „Pausieren“. Eventuell versteckt Windows das Symbol hinter dem kleinen Pfeil.");
    public static string DoneLater => T("You can change everything later in the settings.", "Du kannst alles später in den Einstellungen ändern.");
    public static string SummaryDisplays(string names) => names == "" ? T("No connected display selected", "Kein angeschlossener Bildschirm ausgewählt") : T($"Protected: {names}", $"Geschützt: {names}");
    public static string SummaryLine(string what, bool on) => $"{what}: {(on ? OnLabel : OffLabel)}";
    public static string Never => T("Never", "Nie");
}
