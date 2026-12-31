using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RigTrim
{
    public sealed class Rule
    {
        public Level Level; public string Family, Note, Off; public Regex Match, Tray; public bool Network, Program;
        public Func<Target, bool> Only;
    }

    /// <summary>
    /// What the app knows about each service and program. The Windows services in Quick are all marked "OK to disable" by Microsoft:
    /// https://learn.microsoft.com/windows/iot/iot-enterprise/optimize/services
    /// The ones Microsoft marks "Don't disable" (SysMain, error reporting, diagnostics, Remote Registry) are never suggested.
    /// </summary>
    public static class Catalog
    {
        static Regex R(string p) { return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }

        /// <summary>Without these Windows, the network, the sound, the security or the keyboard stop working.</summary>
        static readonly HashSet<string> Locked = Names(
            "RpcSs RpcEptMapper DcomLaunch LSM SamSs ProfSvc UserManager PlugPlay Power EventLog EventSystem gpsvc Schedule CryptSvc BFE mpssvc WinDefend WdNisSvc Sense MDCoreSvc " +
            "SecurityHealthService wscsvc webthreatdefsvc SgrmBroker Winmgmt Dhcp Dnscache nsi netprofm NlaSvc Netman NetSetupSvc WlanSvc Wcmsvc LanmanWorkstation LanmanServer WinHttpAutoProxySvc " +
            "Audiosrv AudioEndpointBuilder FontCache Themes ShellHWDetection TextInputManagementService TabletInputService StateRepository AppXSvc ClipSVC camsvc TimeBrokerSvc " +
            "SystemEventsBroker CoreMessagingRegistrar BrokerInfrastructure DispBrokerDesktopSvc DisplayEnhancementService TrustedInstaller msiserver wuauserv UsoSvc WaaSMedicSvc BITS sppsvc KeyIso VaultSvc " +
            "TokenBroker NgcSvc NgcCtnrSvc WbioSrvc bthserv BTAGService BthAvctpSvc hidserv DeviceInstall DeviceAssociationService DsmSvc W32Time WpnService vds VSS swprv StorSvc SENS AppIDSvc Appinfo " +
            "seclogon EFS BDESVC WManSvc InstallService LicenseManager SecurityHealthService SystemEventsBroker smphost ProtectedStorage RasMan IKEEXT PolicyAgent");

        static readonly Dictionary<string, Rule> Services = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase);
        static readonly List<Rule> Rules = new List<Rule>();

        static HashSet<string> Names(string s) { return new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase); }
        static void S(Level l, string name, string note) { Services[name] = new Rule { Level = l, Note = note }; }
        static void P(Level l, string family, string match, string note, string off, string tray = null, bool network = false, Func<Target, bool> only = null)
        {
            Rules.Add(new Rule { Level = l, Family = family, Match = R(match), Note = note, Off = off, Tray = tray == null ? null : R(tray), Network = network, Program = true, Only = only });
        }

        static Catalog()
        {
            S(Level.Quick, "DiagTrack", "Sends usage data to Microsoft.");
            S(Level.Quick, "MapsBroker", "Updates offline maps in the background.");
            S(Level.Quick, "RetailDemo", "Only for laptops on display in a store.");
            S(Level.Quick, "Fax", "Sends and receives faxes.");
            S(Level.Quick, "AJRouter", "Talks to old AllJoyn smart devices.");
            S(Level.Quick, "WMPNetworkSvc", "Shares the old Windows Media Player library with other devices.");

            S(Level.Optional, "WSearch", "Indexes your files. Without it, searching in Windows is slower.");
            S(Level.Optional, "Spooler", "Printing. Turn it off only if you never print, not even to PDF.");
            S(Level.Optional, "PhoneSvc", "Phone calls through the laptop.");
            S(Level.Optional, "lfsvc", "Tells apps where you are. Automatic time zone and Find My Device need it.");
            S(Level.Optional, "SCardSvr", "Smart card readers. Some work or digital ID cards need it.");
            S(Level.Optional, "SEMgrSvc", "NFC payments.");
            S(Level.Optional, "WalletService", "The old Windows wallet.");
            S(Level.Optional, "wisvc", "Windows Insider preview builds.");
            S(Level.Optional, "icssvc", "Mobile Hotspot, to share your connection.");
            S(Level.Optional, "SharedAccess", "Internet Connection Sharing. Some virtual machines need it.");
            S(Level.Optional, "TrkWks", "Repairs shortcuts when the original file moves.");
            S(Level.Optional, "PcaSvc", "Suggests settings for old programs that do not run well.");
            S(Level.Optional, "XblAuthManager", "Xbox sign-in. Game Pass and Xbox games need it.");
            S(Level.Optional, "XblGameSave", "Saves Xbox games in the cloud.");
            S(Level.Optional, "XboxNetApiSvc", "Online play in Xbox games.");
            S(Level.Optional, "XboxGipSvc", "Xbox controllers and headsets.");

            S(Level.Caution, "SysMain", "Loads the programs you use most in advance. Microsoft advises against turning it off.");
            S(Level.Caution, "WerSvc", "Error reports. Microsoft advises against turning it off.");
            S(Level.Caution, "DPS", "Finds and repairs problems. Microsoft advises against turning it off.");
            S(Level.Caution, "RemoteRegistry", "Microsoft advises against changing it. It is normally off already.");
            S(Level.Caution, "XTU3SERVICE", "Intel Extreme Tuning Utility. It may hold your processor settings.");

            // Two updaters that nobody needs at every start, and the usage data program that Intel installs next to them.
            P(Level.Quick, "Intel Driver & Support Assistant", @"\bDSA(Tray|Service|UpdateService)\b|Driver (&|and) Support Assistant",
                "Looks for Intel driver updates.", "No update notices. To use it again, turn it back on in Startup Apps.", @"^DSATray$");
            P(Level.Quick, "Intel Killer Performance Suite", @"\bKiller\b|KillerNetwork|KillerControlCenter|KillerIntelligence|KillerPerformance|RivetNetworks|\bxTend(Utility|SoftAP)Service|\bKAPSService\b|\bKNDBWM",
                "Puts some apps first on the network.", "Wi-Fi and Ethernet work without it.", @"^Killer(?!.*Service)", true);
            P(Level.Quick, "Intel Computing Improvement Program", @"QUEENCREEK|Computing Improvement Program", "Sends usage data to Intel.", "Nothing changes for you.");

            // Programs that only save a few seconds the first time you open them.
            const string first = "The first start of the day takes a little longer.", game = "It opens by itself when you start one of its games.";
            P(Level.Quick, "Microsoft Edge", @"MicrosoftEdgeAutoLaunch|MicrosoftEdge(Stable)?_.*\\.*Startup", "Opens the browser in the background before you ask for it.", first, only: Entry);
            P(Level.Quick, "Google Chrome", @"GoogleChromeAutoLaunch", "Opens the browser in the background before you ask for it.", first, only: Entry);
            P(Level.Quick, "iTunes Helper", @"\biTunesHelper\b", "Waits for an iPhone to be connected, to open iTunes.", "You open iTunes yourself.", only: Entry);
            P(Level.Quick, "QuickTime", @"\bqttask\b|QuickTime Task", "The tray icon of a discontinued player.", "The icon goes away.", only: Entry);
            P(Level.Quick, "Adobe Acrobat Helpers", @"Acrobat Assistant|acrotray|AdobeGCInvoker|AdobeGCClient|\bAGCInvoker", "Tray icon and license checks.", "Acrobat opens as always.", only: Entry);
            P(Level.Quick, "Epic Games Launcher", @"EpicGamesLauncher", "The store and the updates of its games.", game, only: Entry);
            P(Level.Quick, "EA App", @"\bEADesktop\b|\bEADM\b|\bEALauncher\b", "The store and the updates of its games.", game, only: Entry);
            P(Level.Quick, "GOG Galaxy", @"GalaxyClient", "The store and the updates of its games.", "You open it yourself.", only: Entry);
            P(Level.Quick, "Ubisoft Connect", @"UbisoftConnect|\bupc\.exe|UbisoftGameLauncher", "The store and the updates of its games.", game, only: Entry);
            P(Level.Quick, "Battle.net", @"Battle\.net", "The store and the updates of its games.", game, only: Entry);

            const string silent = "No messages or calls until you open it.";
            P(Level.Optional, "Steam", @"\bSteam\b.*\bsteam\.exe|\\steam\.exe", "The store, the friends list and the updates of its games.", game, only: Entry);
            P(Level.Optional, "Discord", @"\bDiscord\b", "Chat and voice calls.", silent, only: Entry);
            P(Level.Optional, "Spotify", @"\bSpotify", "Opens the music player when you sign in.", "You open it yourself.", only: Entry);
            P(Level.Optional, "Microsoft Teams", @"MSTeams|TeamsTfw|com\.squirrel\.Teams|\bms-teams\b|TeamsMachineInstaller", "Chat and meetings.", silent, only: Entry);
            P(Level.Optional, "Skype", @"\bSkype", "Chat and calls.", silent, only: Entry);
            P(Level.Optional, "Slack", @"\bSlack\b", "Work chat.", silent, only: Entry);
            P(Level.Optional, "Zoom", @"\bZoom(\.exe|_|\b.*Video)", "Video calls.", "Meetings still open from their link.", only: Entry);
            P(Level.Optional, "WhatsApp", @"WhatsApp", "Chat and calls.", silent, only: Entry);
            P(Level.Optional, "Telegram", @"\bTelegram", "Chat and calls.", silent, only: Entry);
            P(Level.Optional, "Phone Link", @"YourPhone|PhoneExperienceHost", "Shows the notifications and photos of your phone.", "No phone notifications until you open it.", only: Entry);
            P(Level.Optional, "Copilot", @"Microsoft\.Copilot|MicrosoftWindows\.Client\.Copilot", "Opens Copilot in the background.", "You open it yourself.", only: Entry);
            P(Level.Optional, "Docker Desktop", @"Docker Desktop", "Runs containers for development.", "Containers wait until you open it.", only: Entry);
            P(Level.Optional, "Adobe Creative Cloud", @"Creative Cloud|AdobeUpdateService|AdobeARMservice|AGSService|AGMService|CCXProcess", "Updates and license checks.", "Some Adobe apps may ask for it when they open.");
            P(Level.Optional, "Dell SupportAssist", @"SupportAssist", "Checks the laptop and looks for Dell driver updates.", "No checks or notices. The laptop works the same.");
            P(Level.Optional, "Apple Services", @"Apple Mobile Device|Bonjour Service|\biPodService\b", "Connects an iPhone or iPad by cable.", "iTunes does not see the phone.");
            P(Level.Optional, "Java Update", @"SunJavaUpdateSched|\bjusched\b", "Looks for Java updates.", "Update it yourself: old Java versions have security holes.", only: Entry);
            P(Level.Optional, "NVIDIA App", @"NVIDIA App\b|GeForce Experience|NvBackend|NvNodeLauncher|NvDriverUpdate|NvProfileUpdater|NvTmRep", "Driver notices, recording and the in-game overlay.", "The graphics card works the same. The overlay may not open until you open the app.", only: Entry);

            P(Level.Caution, "Intelligo Audio", @"intelli?go\b|\biGo(Sw|Audio|Api)\w*", "Part of the laptop's audio software: it cleans noise from the microphone.", "Sound should keep working, but calls may have more noise.");
            P(Level.Caution, null, @"MSI ?Afterburner", "Applies your graphics card settings: speed, voltage and fan.", "The card uses its normal settings until you open it.", only: Entry);
            P(Level.Caution, null, @"RivaTuner|\bRTSS\b", "Shows frames per second in games and limits them.", "No counter and no limit until you open it.", only: Entry);
            P(Level.Caution, null, @"AlienRig|Rig Companion", "Controls your fans, lights and battery settings.", "They go back to the laptop's own settings.");
            P(Level.Caution, "Alienware Command Center", @"\bAWCC|Alienware Command Center", "Dell's control of lights, fans and game profiles.", "Its lights, profiles and some Fn keys may stop.", only: Entry);
            P(Level.Caution, null, @"SecurityHealth", "The Windows Security icon next to the clock.", "Protection stays on, but you do not see its warnings there.");
            P(Level.Caution, null, @"\bOneDrive\b(?!.*Updater)", "Keeps your files in the cloud and on your other devices.", "Nothing syncs until you open it.", only: Entry);
            P(Level.Caution, null, @"\bDropbox\b|GoogleDriveFS|Google Drive", "Keeps your files in the cloud and on your other devices.", "Nothing syncs until you open it.", only: Entry);
            P(Level.Caution, null, @"\bClaude\b", "Lets Claude reach this laptop.", "Claude cannot reach it until you open the app.", only: Entry);
            P(Level.Caution, null, @"Waves(Svc|Sys|MaxxAudio)|MaxxAudio|RtkAudU|RtkNGUI|Realtek.*Audio|Nahimic", "Part of the laptop's audio software.", "Sound effects and headphone detection may stop.", only: Entry);
            P(Level.Caution, null, @"LGHUB|Logi(tech)?\s?(Options|G HUB)|LogiOptions|\bRazer|SteelSeries", "Settings of your mouse, keyboard or headset.", "Its special buttons and lights may stop.", only: Entry);
            P(Level.Caution, null, @"PowerToys", "Shortcuts and window tools.", "They stop until you open it.", only: Entry);
            P(Level.Caution, null, @"(Google|Edge|Brave|Mozilla|Firefox).{0,3}(Update|Maintenance)|\bgupdate|\bedgeupdate|GoogleUpdater", "Updates the browser.", "The browser can miss security fixes.");
            P(Level.Caution, null, @"antivirus|anti-?malware|endpoint|firewall|\bvpn\b|security", "It looks like part of your security.", "You may lose protection or your work connection.");
            P(Level.Normal, null, @"de-?bloat|bloat.?remov|remov\w*.?bloat", "By its name, it removes preinstalled apps again when you sign in.", "Those apps may come back after a Windows update.", only: Entry);
        }

        static bool Entry(Target t) { return t.Kind != Kind.Service; }
        static readonly Regex Hardware = R(@"nvidia|realtek|\bintel\b|\bdell\b|alienware|\bwaves\b|synaptics|\belan\b|goodix|qualcomm|mediatek|advanced micro|\bamd\b|tobii|logitech");

        public static void Judge(Target t)
        {
            if (t.Kind == Kind.Setting) return; // it comes with its own words
            t.Rule = null; t.Family = null; t.Off = "";
            if (t.Policy) { Say(t, Level.Locked, t.Kind == Kind.Service ? "Protected by Windows." : "Set by an organization policy."); return; }
            if (t.Kind == Kind.Service && Locked.Contains(t.Id)) { Say(t, Level.Locked, "Windows needs it."); return; }
            Rule r;
            if (t.Kind == Kind.Service && Services.TryGetValue(t.Id, out r)) { t.Rule = r; Say(t, r.Level, r.Note); return; }
            string text = t.Id + "\n" + t.Name + "\n" + t.Path;
            bool windows = t.Kind == Kind.Service && t.Company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var x in Rules)
            {
                if (windows && x.Level != Level.Caution || x.Only != null && !x.Only(t) || !x.Match.IsMatch(text)) continue;
                t.Rule = x; t.Family = x.Family; Say(t, x.Level, x.Note); t.Off = x.Off; if (t.Kind != Kind.Service && x.Level != Level.Quick) Explain.Gone(t); return;
            }
            if (t.Kind != Kind.Service) { Explain.Unknown(t, Hardware.IsMatch(t.Company)); return; }
            if (windows) Say(t, Level.Caution, t.About != "" ? t.About : "Part of Windows.");
            else if (Hardware.IsMatch(t.Company)) Say(t, Level.Caution, "Part of a driver or of the laptop's own software.");
            else Say(t, Level.Normal, t.About != "" ? t.About : t.Company != "" ? "Installed by " + t.Company.TrimEnd('.') + "." : "");
        }

        static void Say(Target t, Level l, string note) { t.Level = l; t.Note = note; }
    }
}
