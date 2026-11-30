using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CardboardXR.UI
{
    // Material 3's design tokens as the app uses them, following Material Design for XR
    // (developer.android.com/design/ui/xr): the baseline dark color scheme, the type scale, shapes,
    // and how big a dp is in the world.
    //   Android XR sizes UI in dp, at 0.868 dmm each; a dmm is a millimeter seen from a meter away, so
    //   1 dp at distance d is 0.868 d mm. A phone in a Cardboard viewer has about half a headset's
    //   pixels per degree, so everything is CardboardScale times bigger than that: 14 dp text, XR's
    //   smallest, would otherwise be about 9 pixels tall per eye. Proportions are untouched.
    // World-space canvases here use one canvas unit per dp (see M3Canvas), so sizes in code are dp.
    public static class M3Theme
    {
        public const float k_DpToDmm = 0.868f;
        public const float k_DefaultCardboardScale = 1.6f;

        // Set at startup from the "uiScale" launch option (percent); see UiScaleOption.
        public static float CardboardScale { get; set; } = k_DefaultCardboardScale;

        // Where Android XR puts a panel: 1.75 m away, its middle 5 degrees below eye level.
        public const float k_PanelDistance = 1.75f;
        public const float k_PanelPitch = -5f;
        // Nearer than that, for the app's own overlay (the settings panel), so it's always in front of
        // a scene's panels rather than cutting through them. Sizes are angular, so it looks the same.
        public const float k_OverlayDistance = 1.25f;

        public static float DpToMeters(float dp, float distance) => dp * k_DpToDmm * 1e-3f * distance * CardboardScale;

        // Apple Vision Pro (visionOS) translucent smoked-glass palette (analytical SDF shader, zero 9-slice seams).
        public static readonly Color Primary = Hex(0xF2F7FF, 0.94f);
        public static readonly Color OnPrimary = Hex(0x0A101D);
        public static readonly Color PrimaryContainer = Hex(0x1D3B63, 0.62f);
        public static readonly Color OnPrimaryContainer = Hex(0xE8F4FF);
        public static readonly Color SecondaryContainer = Hex(0x30394D, 0.54f);
        public static readonly Color OnSecondaryContainer = Hex(0xFFFFFF);
        public static readonly Color Surface = Hex(0x0A0D14);
        public static readonly Color SurfaceContainer = Hex(0x0D111A, 0.75f);
        public static readonly Color SurfaceContainerHigh = Hex(0x161B26, 0.80f);
        public static readonly Color SurfaceContainerHighest = Hex(0x363F54, 0.62f);
        public static readonly Color OnSurface = Hex(0xFFFFFF);
        public static readonly Color OnSurfaceVariant = Hex(0xC6D0E0);
        public static readonly Color Outline = Hex(0xFFFFFF, 0.38f);
        public static readonly Color OutlineVariant = Hex(0xFFFFFF, 0.16f);
        public static readonly Color Error = Hex(0xFF6961);
        public static readonly Color InverseSurface = Hex(0xF5F8FC, 0.96f);
        public static readonly Color InverseOnSurface = Hex(0x0C111C);

        // Additional visionOS glass semantic tokens.
        public static readonly Color GlassRecessed = Hex(0x0F131D, 0.44f);
        public static readonly Color GlassAccent = Hex(0x5AC8FA, 0.95f);
        public static readonly Color StarGold = Hex(0xFFD60A, 0.96f);
        public static readonly Color GlassRestingBar = Hex(0xFFFFFF, 0.58f);

        // State layers: luminous visionOS specular hover lift over translucent glass.
        public const float k_HoverOpacity = 0.22f;
        public const float k_PressedOpacity = 0.32f;
        // Disabled: content at 38%, container at 12% of on-surface.
        public const float k_DisabledContent = 0.38f;
        public const float k_DisabledContainer = 0.12f;

        // Corner radii, in dp. Full rounds a shape's shorter side into a circle or capsule.
        public const float k_ShapeFull = 1000f;
        public const float k_ShapePanel = 42f;
        public const float k_ShapeDialog = 30f;
        public const float k_ShapeLarge = 24f;
        public const float k_ShapeCard = 20f;
        public const float k_ShapeSmall = 16f;

        // Spatial elevation, in dp toward the viewer.
        public const float k_ElevationOrbiter = 16f;
        public const float k_ElevationPopup = 32f;
        public const float k_ElevationDialog = 56f;

        // Targets: 56 dp, 8 dp apart.
        public const float k_Target = 56f;
        public const float k_TargetGap = 8f;

        public enum Type
        {
            HeadlineSmall,
            TitleLarge,
            TitleMedium,
            BodyLarge,
            BodyMedium,
            LabelLarge,
        }

        // Size in dp, and whether it's set in the medium weight. Nothing under 14 dp, XR's minimum.
        public static (float size, bool medium) Style(Type type) => type switch
        {
            Type.HeadlineSmall => (24f, false),
            Type.TitleLarge => (22f, false),
            Type.TitleMedium => (16f, true),
            Type.BodyLarge => (16f, false),
            Type.BodyMedium => (14f, false),
            _ => (14f, true),
        };

        // WCAG contrast ratio between two colors, for checking pairs of roles.
        public static float Contrast(Color a, Color b)
        {
            var la = Luminance(a);
            var lb = Luminance(b);
            return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
        }

        static float Luminance(Color c)
        {
            static float Channel(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Channel(c.r) + 0.7152f * Channel(c.g) + 0.0722f * Channel(c.b);
        }

        public static Color WithAlpha(Color color, float alpha) => new(color.r, color.g, color.b, alpha);

        // Apple visionOS-style anchored window orientation: strictly level (0 deg roll, upright relative to
        // gravity), facing the viewer horizontally with a gentle ergonomic tilt toward the eyes.
        public static Quaternion FacingRotation(Vector3 panelPosition, Vector3 headPosition, float maxTiltDeg = 14f)
        {
            var offset = panelPosition - headPosition;
            var dist = offset.magnitude;
            if (dist < 1e-4f)
                return Quaternion.identity;
            var yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            var elevDeg = Mathf.Asin(Mathf.Clamp(offset.y / dist, -0.95f, 0.95f)) * Mathf.Rad2Deg;
            var pitch = -Mathf.Clamp(elevDeg * 0.45f, -maxTiltDeg, maxTiltDeg);
            return Quaternion.Euler(pitch, yaw, 0f);
        }

        // Full spherical facing for floating follow-me windows: tangent to a sphere around the viewer's
        // eyes (0 deg roll) so windows placed high look down at you and windows placed low look up at you.
        public static Quaternion SphericalFacingRotation(Vector3 panelPosition, Vector3 headPosition)
        {
            var offset = panelPosition - headPosition;
            var dist = offset.magnitude;
            if (dist < 1e-4f)
                return Quaternion.identity;
            var yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            var elevDeg = Mathf.Asin(Mathf.Clamp(offset.y / dist, -0.96f, 0.96f)) * Mathf.Rad2Deg;
            return Quaternion.Euler(-elevDeg, yaw, 0f);
        }

        static Color Hex(int rgb, float alpha = 1f) =>
            new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
    }

    public enum AppLanguage
    {
        English = 0,
        Italian = 1,
    }

    // Global runtime localization (defaults to English on first launch, switchable to Italian in Preferences).
    public static class AppLocalization
    {
        public const string LanguagePrefsKey = "CardboardXR.Language";

        static AppLanguage s_Current = AppLanguage.English;
        static bool s_Loaded;

        public static event Action<AppLanguage> Changed;

        public static AppLanguage Current
        {
            get
            {
                EnsureLoaded();
                return s_Current;
            }
        }

        public static bool IsItalian => Current == AppLanguage.Italian;
        public static bool IsEnglish => Current == AppLanguage.English;

        public static void ReloadForTests()
        {
            s_Loaded = false;
            s_Current = AppLanguage.English;
        }

        public static void SetLanguage(AppLanguage language)
        {
            EnsureLoaded();
            if (s_Current == language)
                return;
            s_Current = language;
            PlayerPrefs.SetString(LanguagePrefsKey, language == AppLanguage.Italian ? "it" : "en");
            PlayerPrefs.Save();
            Changed?.Invoke(language);
        }

        public static string T(string english, string italian) => IsItalian ? italian : english;

        public static string Translate(string source)
        {
            if (string.IsNullOrEmpty(source))
                return source;
            if (IsEnglish)
                return s_ItToEn.TryGetValue(source, out var en) ? en : TryTranslateDynamicToEnglish(source);
            return s_EnToIt.TryGetValue(source, out var it) ? it : source;
        }

        static void EnsureLoaded()
        {
            if (s_Loaded)
                return;
            s_Loaded = true;
            var saved = PlayerPrefs.GetString(LanguagePrefsKey, "");
            s_Current = string.Equals(saved, "it", StringComparison.OrdinalIgnoreCase)
                ? AppLanguage.Italian
                : AppLanguage.English;
        }

        static string TryTranslateDynamicToEnglish(string s)
        {
            if (TryStripPrefix(s, "Pagina ", out var restPage))
            {
                var bulletIdx = restPage.IndexOf("  •  ", StringComparison.Ordinal);
                if (bulletIdx >= 0)
                {
                    var pageNums = restPage.Substring(0, bulletIdx);
                    var tail = restPage.Substring(bulletIdx + 5);
                    return $"Page {pageNums}  •  {Translate(tail)}";
                }
                return $"Page {restPage}";
            }
            if (TryStripPrefix(s, "Cartella ", out var folderNum) && int.TryParse(folderNum, out _))
                return $"Folder {folderNum}";
            if (TryStripPrefix(s, "Aggiungi a ", out var folderNameAdd))
                return $"Add to {folderNameAdd}";
            if (TryStripPrefix(s, "Aggiungi o rimuovi app in ", out var folderNameEdit))
                return $"Add or remove apps in {folderNameEdit}";
            if (TryStripPrefix(s, "Apri cartella ", out var folderOpenName))
                return $"Open folder {folderOpenName}";
            if (TryStripPrefix(s, "Cerca in ", out var catName) && catName.EndsWith("...", StringComparison.Ordinal))
                return $"Search in {catName}";
            if (TryStripPrefix(s, "Nessun risultato per ", out var noRes))
                return $"No results for {noRes}";
            if (TryStripPrefix(s, "Apri ", out var openLabel) && openLabel.EndsWith(" dal telefono", StringComparison.Ordinal))
            {
                var app = openLabel.Substring(0, openLabel.Length - " dal telefono".Length);
                return $"Open {app} from phone";
            }
            if (TryStripPrefix(s, "Download ", out var dlName) && dlName.EndsWith("...", StringComparison.Ordinal))
                return $"Downloading {dlName}";
            if (s.EndsWith(" aggiunta alla Home", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " aggiunta alla Home".Length) + " added to Home";
            if (s.EndsWith(" rimossa dalla Home", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " rimossa dalla Home".Length) + " removed from Home";
            if (TryStripPrefix(s, "In attesa su Schermo ", out var waitScreen))
                return $"Waiting on Screen {waitScreen}";
            if (TryStripPrefix(s, "Schermo ", out var screenNum))
                return $"Screen {screenNum}";
            if (TryStripPrefix(s, "+ Nuovo Schermo ", out var newScreenCount))
                return $"+ New Screen {newScreenCount}";
            if (TryStripPrefix(s, "Avvio ", out var launching))
                return $"Launching {launching}";
            if (TryStripPrefix(s, "Chiudi ", out var closeApp))
                return $"Close {closeApp}";
            if (s.EndsWith(" aperte", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " aperte".Length) + " open";
            if (TryStripPrefix(s, "Per aprire ", out var limitBody) && limitBody.Contains(", chiudine una tra le app aperte:"))
            {
                var appName = limitBody.Substring(0, limitBody.IndexOf(",", StringComparison.Ordinal));
                return $"To open {appName}, close one of the open apps:";
            }
            if (TryStripPrefix(s, "Troppe app aperte ", out var limitCount))
                return $"Too many open apps {limitCount}";
            if (TryStripPrefix(s, "Videochiamata • ", out var videoCaller))
                return $"Video Call • {videoCaller}";
            if (TryStripPrefix(s, "Chiamata • ", out var audioCaller))
                return $"Call • {audioCaller}";
            if (TryStripPrefix(s, "Visore caldo • ", out var hotTemp))
                return $"Hot headset • {hotTemp}";
            if (TryStripPrefix(s, "Connesso: ", out var jcConn))
                return $"Connected: {jcConn.Replace("IMU attivo", "IMU active").Replace("solo tasti/stick", "buttons/stick only")}";
            if (TryStripPrefix(s, "Joy-Con 1: associa in Bluetooth Android • Joy-Con 2: ", out var jcStatus))
                return $"Joy-Con 1: pair in Android Bluetooth • Joy-Con 2: {Translate(jcStatus)}";
            if (TryStripPrefix(s, "Errore: ", out var errBody))
                return $"Error: {errBody}";
            if (TryStripPrefix(s, "Caricamento video in corso… ", out var vidPct))
                return $"Loading video… {vidPct}";
            if (TryStripPrefix(s, "Caricamento di ", out var vidName))
                return $"Loading {vidName}";
            if (s.EndsWith(" modelli Sketchfab", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " modelli Sketchfab".Length) + " Sketchfab models";
            if (s == "1 foto")
                return "1 photo";
            if (s.EndsWith(" foto", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " foto".Length) + " photos";
            if (s == "1 quadro nella stanza")
                return "1 frame in room";
            if (s.EndsWith(" quadri nella stanza", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " quadri nella stanza".Length) + " frames in room";
            if (s == "1 oggetto fissato")
                return "1 object placed";
            if (s.EndsWith(" oggetti fissati", StringComparison.Ordinal))
                return s.Substring(0, s.Length - " oggetti fissati".Length) + " objects placed";
            if (TryStripPrefix(s, "Nessun modello Sketchfab trovato per ", out var noSk))
                return $"No Sketchfab models found for {noSk}";
            if (TryStripPrefix(s, "Download… ", out var dlPct))
                return $"Downloading… {dlPct}";
            if (TryStripPrefix(s, "Connesso come ", out var skUser) && skUser.EndsWith(" • Pronto per il download", StringComparison.Ordinal))
                return "Connected as " + skUser.Substring(0, skUser.Length - " • Pronto per il download".Length) + " • Ready to download";
            var diIdx = s.IndexOf(" di ", StringComparison.Ordinal);
            if (diIdx > 0 && int.TryParse(s.Substring(0, diIdx), out _) && int.TryParse(s.Substring(diIdx + 4), out _))
                return s.Substring(0, diIdx) + " of " + s.Substring(diIdx + 4);
            return s;
        }

        static bool TryStripPrefix(string value, string prefix, out string rest)
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
            {
                rest = value.Substring(prefix.Length);
                return true;
            }
            rest = null;
            return false;
        }

        static readonly Dictionary<string, string> s_EnToIt = new(StringComparer.Ordinal)
        {
            ["Apps"] = "App",
            ["Skip"] = "Salta",
            ["Scan Room"] = "Scansiona Stanza",
            ["Raise your hand into view to pinch"] = "Alza la mano davanti alla fotocamera per fare pinch",
            ["Scanning your room"] = "Scansione della stanza",
            ["Look around slowly, at the floor and any tables."] = "Guardati intorno lentamente, verso il pavimento e i tavoli.",
            ["Starting tracking… move the phone a little."] = "Avvio tracciamento… muovi leggermente il telefono.",
            ["Reset"] = "Azzera",
            ["Sure?"] = "Sicuro?",
            ["Undo"] = "Annulla",
            ["Room"] = "Stanza",
            ["Library"] = "Libreria",
            ["Next"] = "Avanti",
            ["Format"] = "Formato",
            ["Move portal"] = "Sposta portale",
            ["Set viewer"] = "Imposta visore",
            ["Phone view"] = "Vista telefono",
            ["Viewer view"] = "Vista visore",
            ["Open settings"] = "Apri impostazioni",
            ["Cancel"] = "Annulla",
            ["Use Cardboard v1"] = "Usa Cardboard v1",
            ["Reading viewer..."] = "Lettura visore...",
        };

        static readonly Dictionary<string, string> s_ItToEn = new(StringComparer.Ordinal)
        {
            // Core toolbar, AppLibrary & DemoCatalog
            ["Torcia"] = "Torch",
            ["Ambienti"] = "Environments",
            ["Controllo"] = "Control",
            ["Gestisci app"] = "Manage Apps",
            ["Notifiche"] = "Notifications",
            ["Pulisci"] = "Clean",
            ["Esci"] = "Exit",
            ["Fluttuante"] = "Floating",
            ["Preferenze"] = "Preferences",
            ["Scegli tra fotocamera principale e grandangolare 0.5x"] = "Choose between main and 0.5x ultrawide camera",
            ["Schermi Live"] = "Live Screens",
            ["Ricevi schermi e video live da PC, Mac, iPad e iPhone"] = "Receive live screens and video from PC, Mac, iPad and iPhone",
            ["App Telefono"] = "Phone Apps",
            ["App del telefono in VR con Shizuku, verticali e ruotabili"] = "Phone apps in VR with Shizuku, vertical and rotatable",
            ["Quadri"] = "Frames",
            ["Metti le tue foto come quadri spaziali nella stanza"] = "Place your photos as spatial frames in the room",
            ["Oggetti"] = "Objects",
            ["Posiziona oggetti 3D Poly Haven nella tua stanza"] = "Place 3D Poly Haven objects in your room",
            ["Controlla musica e video in riproduzione"] = "Control playing music and video",
            ["Aggiungi"] = "Add",
            ["Aggiungi app del telefono alla Home"] = "Add phone apps to Home",
            ["Cartella"] = "Folder",
            ["Gestisci"] = "Manage",
            ["Fine"] = "Done",
            ["Indietro"] = "Back",
            ["Ambienti 360°"] = "360° Environments",
            ["Colore Sala Cinema"] = "Cinema Room Color",
            ["Stanza AR"] = "AR Room",
            ["Categorie"] = "Categories",
            ["Aggiungi app alla Home"] = "Add Apps to Home",
            ["Cerca per nome..."] = "Search by name...",
            ["Caricamento app del telefono..."] = "Loading phone apps...",
            ["Caricamento catalogo Poly Haven..."] = "Loading Poly Haven catalog...",
            ["Nessun ambiente disponibile in questa categoria"] = "No environments available in this category",
            ["Scegli il colore della Sala Cinema"] = "Choose Cinema Room color",
            ["Griglia 4-5-4 cartella ambienti"] = "4-5-4 environment folder grid",
            ["Tocca gli ambienti per aggiungerli o rimuoverli dalla cartella"] = "Tap environments to add or remove from folder",
            ["Tocca un ambiente per toglierlo dalla cartella"] = "Tap an environment to remove it from folder",
            ["Tocca gli ambienti da includere"] = "Tap environments to include",
            ["Tocca le app per aggiungerle o rimuoverle dalla cartella"] = "Tap apps to add or remove from folder",
            ["Tocca un'app per aggiungerla o rimuoverla dalla Home"] = "Tap an app to add or remove from Home",
            ["Gestisci app • < / > sposta • X rimuovi app telefono"] = "Manage apps • < / > move • X remove phone app",
            ["Gestisci cartella • < / > sposta • X togli dalla cartella"] = "Manage folder • < / > move • X remove from folder",
            ["Connessione a Poly Haven..."] = "Connecting to Poly Haven...",
            ["Download fallito"] = "Download failed",
            ["Salva"] = "Save",
            ["Cerca"] = "Search",

            // Control Center
            ["Volumi e Luce"] = "Volumes & Light",
            ["Controlli"] = "Controls",
            ["Multimedia"] = "Media",
            ["Nessun brano"] = "No track",
            ["Avvia audio o video"] = "Play audio or video",
            ["Chiamate"] = "Calls",
            ["Sveglie"] = "Alarms",
            ["Suoneria"] = "Ring",
            ["Luce"] = "Light",
            ["Non Disturb."] = "Do Not Dist.",
            ["Luce Notte"] = "Night Light",
            ["Ottica CA"] = "CA Optics",
            ["Aereo"] = "Airplane",
            ["Viaggio"] = "Travel",
            ["Centra"] = "Recenter",
            ["Registra"] = "Record",
            ["Raffredda"] = "Cooling",
            ["Risparmio"] = "Battery",
            ["Imp. Tel."] = "Phone Set.",

            // Settings / Preferences
            ["Generali"] = "General",
            ["Chiudi"] = "Close",
            ["Visore"] = "Headset",
            ["Watch & Cursore"] = "Watch & Cursor",
            ["Finestre & App"] = "Windows & Apps",
            ["Sistema"] = "System",
            ["Dispositivi"] = "Devices",
            ["Mappatura"] = "Mapping",
            ["Fotocamera Passthrough"] = "Passthrough Camera",
            ["Principale (6DoF)"] = "Main (6DoF)",
            ["Grandangolare (0.5×)"] = "Ultrawide (0.5×)",
            ["Grandangolare 0.5× (~110° FOV, default): massimo angolo per mani, pinch e scorrimento."] = "Ultrawide 0.5× (~110° FOV, default): widest view for hands, pinch and scrolling.",
            ["Principale (~68° FOV): tracciamento 6DoF ARCore completo e ancoraggio spaziale."] = "Main (~68° FOV): full 6DoF ARCore tracking and spatial anchoring.",
            ["Camera Mobile (Anti-Nausea)"] = "Moving Camera (Anti-Nausea)",
            ["Attiva (Mobile)"] = "On (Moving)",
            ["Fissa su schermo"] = "Locked to Screen",
            ["Camera mobile (6DoF): compensa la rotazione per ridurre la nausea restando ancorata al mondo."] = "Moving camera (6DoF): compensates head rotation to reduce nausea while world-anchored.",
            ["Camera fissa su schermo: la visuale resta centrata davanti agli occhi senza ritardi di movimento."] = "Locked to screen: view stays centered before your eyes with zero motion lag.",
            ["Pinch tramite Fotocamera"] = "Camera Vision Pinch",
            ["Attivo"] = "On",
            ["Disattivato"] = "Off",
            ["Pinch visivo attivo: tocca per cliccare o tieni premuto e trascina per scorrere."] = "Vision pinch active: pinch to click or hold and drag to scroll.",
            ["Pinch visivo disattivato. Il rilevamento del palmo aperto per la Home resta sempre attivo."] = "Vision pinch disabled. Open-palm Home gesture always stays active.",
            ["Tracciamento Spaziale"] = "Spatial Tracking",
            ["3DoF (Grandangolare)"] = "3DoF (Ultrawide)",
            ["Cursore Dinamico (Auto-Nascondi)"] = "Dynamic Cursor (Auto-Hide)",
            ["Dinamico"] = "Dynamic",
            ["Sempre Visibile"] = "Always Visible",
            ["Cursore sempre visibile ovunque nello spazio."] = "Cursor stays visible everywhere in space.",
            ["Si nasconde lontano dalle finestre. Con Watch o Joy-Con resta sempre visibile."] = "Hides away from windows. Always visible with Watch or Joy-Con.",
            ["Cursore Giroscopio Pixel Watch"] = "Pixel Watch Gyro Cursor",
            ["Muovi il cursore a schermo ruotando il polso con il giroscopio del Pixel Watch."] = "Move the screen cursor by rotating your wrist with Pixel Watch gyro.",
            ["Cursore fisso al centro dello schermo (come senza Watch)."] = "Cursor locked at screen center (same as without Watch).",
            ["Sposta / Ridimensiona Finestre"] = "Move / Resize Windows",
            ["Giroscopio Watch"] = "Watch Gyro",
            ["Sguardo"] = "Gaze",
            ["Trascini e ridimensioni le finestre ruotando il polso con il Watch."] = "Drag and resize windows by rotating your wrist with Watch.",
            ["Le finestre seguono lo sguardo durante trascinamento e ridimensionamento."] = "Windows follow your gaze while dragging and resizing.",
            ["Asse Y Cursore Pixel Watch"] = "Pixel Watch Cursor Y-Axis",
            ["Normale"] = "Normal",
            ["Invertito"] = "Inverted",
            ["App Telefono in Contemporanea"] = "Concurrent Phone Apps",
            ["Limite 3 App"] = "3 App Limit",
            ["Infinite"] = "Unlimited",
            ["Blocco rimosso: puoi aprire infinite app telefono contemporaneamente."] = "Limit removed: open unlimited concurrent phone apps.",
            ["Massimo 3 app telefono aperte insieme per proteggere memoria e fluidità."] = "Maximum 3 concurrent phone apps to protect memory and smoothness.",
            ["Riflessi Finestre App"] = "App Window Reflections",
            ["Attivi"] = "On",
            ["Disattivati"] = "Off",
            ["Riflesso vetro attivo sulle finestre (sempre disattivo in modalità Cinema curva)."] = "Glass reflections active on windows (always off in curved Cinema mode).",
            ["Riflesso vetro disattivato su tutte le finestre delle app."] = "Glass reflections disabled on all app windows.",
            ["Avviso Visore Troppo Caldo"] = "Overheat Headset Alert",
            ["Attivo (60 °C)"] = "On (60 °C)",
            ["Mostra l'avviso visore troppo caldo quando la temperatura supera i 60 °C."] = "Shows overheat alert banner when headset temperature exceeds 60 °C.",
            ["Avviso visore troppo caldo disattivato."] = "Overheat headset alert disabled.",
            ["Lingua"] = "Language",
            ["Shizuku (App, Notifiche, Media)"] = "Shizuku (Apps, Notifications, Media)",
            ["Stato Shizuku in verifica…"] = "Checking Shizuku status…",
            ["Shizuku pronto • App telefono, notifiche e media attivi."] = "Shizuku ready • Phone apps, notifications and media active.",
            ["Shizuku pronto • Attiva l'accesso alle notifiche."] = "Shizuku ready • Enable notification access.",
            ["Configura Shizuku per app del telefono, banner notifiche e controllo media."] = "Configure Shizuku for phone apps, notification banners and media control.",
            ["Configura"] = "Configure",
            ["Impostazioni Telefono"] = "Phone Settings",
            ["Apri le impostazioni complete di Android in una finestra fluttuante."] = "Open full Android settings in a floating window.",
            ["Apri Fluttuante"] = "Open Floating",
            ["Telecomando Selfie Bluetooth"] = "Bluetooth Selfie Remote",
            ["Tastino scatto BT attivo: premi per click, tieni premuto per trascinare."] = "BT shutter active: press to click, hold to drag.",
            ["Telecomando selfie disattivato: i tasti volume/fotocamera usano il comportamento di sistema."] = "Selfie remote disabled: volume/camera keys use default system behavior.",
            ["Collega Joy-Con 2 (BLE)"] = "Connect Joy-Con 2 (BLE)",
            ["Disconnetti Joy-Con 2"] = "Disconnect Joy-Con 2",
            ["Interrompi ricerca BLE"] = "Stop BLE Scan",
            ["Cursore IMU Attivo"] = "IMU Cursor On",
            ["Asse Y: Normale"] = "Y-Axis: Normal",
            ["Mappatura Comandi Joy-Con"] = "Joy-Con Button Mapping",
            ["Assegna"] = "Assign",
            ["Cicla"] = "Cycle",
            ["Premi tasto sul Joy-Con…"] = "Press a Joy-Con button…",
            ["Inattivo"] = "Idle",
            ["Cattura"] = "Capture",
            ["Su"] = "Up",
            ["Giù"] = "Down",
            ["Sinistra"] = "Left",
            ["Destra"] = "Right",
            ["Pinch / Trascina"] = "Pinch / Drag",
            ["Indietro App"] = "App Back",
            ["Lista App"] = "App List",
            ["Centro Notifiche"] = "Notification Center",
            ["Centro Controllo"] = "Control Center",
            ["Chiudi App"] = "Close App",
            ["Ricentra Cursore"] = "Recenter Cursor",
            ["Nessuno"] = "None",

            // System Modals, Notifications, Media, Shizuku
            ["Pulire lo spazio?"] = "Clean Space?",
            ["Chiude tutte le app aperte ed elimina quadri e oggetti."] = "Closes all open apps and removes placed frames and objects.",
            ["Annulla"] = "Cancel",
            ["Modalità Raffreddamento"] = "Cooling Mode",
            ["Disattiva fotocamera e tracciamento mani impostando un ambiente scuro.\n\nPotrai interagire solo con Pixel Watch, Joy-Con o tasto Bluetooth. Si disattiva da sola quando il telefono si raffredda."] =
                "Disables camera and hand tracking inside a dark environment.\n\nYou can still interact with Pixel Watch, Joy-Con, or a Bluetooth shutter. Turns off automatically once cool.",
            ["Disattiva Raffreddamento"] = "Exit Cooling Mode",
            ["Disattiverai la modalità raffreddamento, vuoi continuare?\n\nLa fotocamera e il tracciamento verranno riattivati."] =
                "You are about to exit Cooling Mode, continue?\n\nCamera passthrough and hand tracking will turn back on.",
            ["Attiva"] = "Enable",
            ["Continua"] = "Continue",
            ["Gestore Multimediale"] = "Media Controller",
            ["Nessun contenuto in riproduzione"] = "Nothing playing",
            ["Avvia un brano o un video sul dispositivo"] = "Start music or video on your phone",
            ["Avvia musica o video sul telefono"] = "Start music or video on your phone",
            ["In riproduzione"] = "Now Playing",
            ["Senza titolo"] = "Untitled",
            ["Accesso alle notifiche disattivato"] = "Notification access disabled",
            ["Nessuna notifica recente"] = "No recent notifications",
            ["Notifica"] = "Notification",
            ["Nuova notifica"] = "New notification",
            ["Rispondi"] = "Reply",
            ["Rifiuta"] = "Decline",
            ["Silenzia"] = "Silence",
            ["Videochiamata in arrivo (camera esterna)"] = "Incoming video call (external camera)",
            ["Chiamata in arrivo"] = "Incoming call",
            ["Visore troppo caldo"] = "Headset overheating",
            ["Attiva modalità raffreddamento"] = "Enable Cooling Mode",
            ["Tocca per gestire sul telefono"] = "Tap to manage on phone",
            ["SVEGLIA"] = "ALARM",
            ["Sveglia"] = "Alarm",
            ["Sveglia in corso"] = "Alarm ringing",
            ["Timer scaduto"] = "Timer finished",
            ["Evento di sistema"] = "System event",
            ["Posticipa"] = "Snooze",
            ["Disattiva"] = "Dismiss",
            ["Configura Shizuku"] = "Set up Shizuku",
            ["Per un'esperienza completa su CardboardXR attiva Shizuku.\nPotrai aprire vere app Android, controllare media e notifiche,\ne attivare la torcia rapidamente."] =
                "Enable Shizuku for the full CardboardXR experience.\nOpen real Android apps, control media and notifications,\nand toggle the flashlight quickly.",
            ["Verifica stato Shizuku..."] = "Checking Shizuku status...",
            ["Apri Shizuku"] = "Open Shizuku",
            ["Aggiorna"] = "Refresh",
            ["Continua senza Shizuku"] = "Continue without Shizuku",
            ["Tutto pronto — Inizia"] = "All set — Get Started",
            ["Shizuku e accesso notifiche attivi!"] = "Shizuku and notification access active!",
            ["Shizuku attivo! Premi Inizia per completare."] = "Shizuku active! Tap Get Started to finish.",
            ["Shizuku in esecuzione • Autorizzazione richiesta"] = "Shizuku running • Permission required",
            ["Autorizza Shizuku"] = "Authorize Shizuku",
            ["Connessione a Shizuku in corso..."] = "Connecting to Shizuku...",
            ["Connessione..."] = "Connecting...",
            ["Shizuku non installato sul dispositivo"] = "Shizuku not installed on device",
            ["Avvia il servizio Shizuku dall'app Shizuku"] = "Start the Shizuku service from the Shizuku app",

            // Keyboards
            ["Tasti"] = "Keys",
            ["Spazio"] = "Space",
            ["Canc"] = "Del",
            ["A capo"] = "Enter",
            ["Voce"] = "Voice",
            ["Cerca / Invio"] = "Search / Go",
            ["Invio"] = "Enter",
            ["Maiusc"] = "Shift",

            // Starter Environments & Cinema Colors & Categories & Sorts
            ["Spiaggia di Mondello"] = "Mondello Beach",
            ["Tramonto a Venezia"] = "Venice Sunset",
            ["Alpi"] = "Alps",
            ["Notte Stellata"] = "Starry Night",
            ["Foresta Pluviale"] = "Rainforest Trail",
            ["Parco d'Autunno"] = "Autumn Park",
            ["Salotto Camino"] = "Fireplace Room",
            ["Cielo Dorato"] = "Golden Sky",
            ["Sala Cinema"] = "Cinema Room",
            ["Nero"] = "Black",
            ["Blu Notte"] = "Midnight Blue",
            ["Rosso"] = "Crimson",
            ["Viola"] = "Purple",
            ["Blu Oceano"] = "Ocean Blue",
            ["Smeraldo"] = "Emerald",
            ["Turchese"] = "Teal",
            ["Oro"] = "Gold",
            ["Tramonto"] = "Sunset",
            ["Fucsia"] = "Magenta",
            ["Verde Bosco"] = "Forest Green",
            ["Ardesia"] = "Slate",
            ["Bianco Perla"] = "Pearl White",
            ["Rovine e abbandonati"] = "Urban & Abandoned",
            ["Costa e acque"] = "Coast & Water",
            ["Deserto e arido"] = "Desert & Arid",
            ["Campi e campagna"] = "Fields & Countryside",
            ["Foresta e bosco"] = "Forest & Woodland",
            ["Industriale"] = "Industrial",
            ["Interni"] = "Interiors",
            ["Montagne e colline"] = "Mountains & Hills",
            ["Parchi e giardini"] = "Parks & Gardens",
            ["Cieli puri"] = "Pure Skies",
            ["Strade e città"] = "Streets & Cities",
            ["Tutti"] = "All",
            ["Tutte (18)"] = "All (18)",
            ["Arredo"] = "Furniture",
            ["Decorazioni"] = "Decor",
            ["Piante"] = "Plants",
            ["Luci"] = "Lighting",
            ["Elettronica"] = "Electronics",
            ["Natura"] = "Nature",
            ["Veicoli"] = "Vehicles",
            ["Animali"] = "Animals",
            ["Arte"] = "Art",
            ["Architettura"] = "Architecture",
            ["Personaggi"] = "Characters",
            ["Storia e Arte"] = "History & Art",
            ["Cibo e Bevande"] = "Food & Drink",
            ["Scienza e Tech"] = "Science & Tech",
            ["Moda"] = "Fashion & Style",
            ["Musica"] = "Music",
            ["Luoghi"] = "Places & Travel",
            ["Sport"] = "Sports",
            ["Persone"] = "People",
            ["Militaria"] = "Weapons & Military",
            ["Attualità"] = "News & Politics",
            ["Popolari"] = "Popular",
            ["Più visti"] = "Most Viewed",
            ["Recenti"] = "Recent",
            ["Pertinenza"] = "Relevance",

            // Demos (PhoneApps, Browser, StreamCast, Quadri, Oggetti, Video)
            ["Disponi"] = "Arrange",
            ["Autorizza"] = "Authorize",
            ["Riprova"] = "Retry",
            ["Shizuku non trovato • Installa Shizuku sul telefono"] = "Shizuku not found • Install Shizuku on phone",
            ["Shizuku non attivo • Avvia il servizio in Shizuku"] = "Shizuku inactive • Start service in Shizuku",
            ["Permesso Shizuku richiesto per aprire le app"] = "Shizuku permission required to open apps",
            ["Connessione al servizio Shizuku in corso..."] = "Connecting to Shizuku service...",
            ["Shizuku pronto • Scegli un'app (vista tablet o telefono, max 3)"] = "Shizuku ready • Pick an app (tablet or phone view, max 3)",
            ["Esci da Schermo Intero"] = "Exit Fullscreen",
            ["+ Finestra"] = "+ Window",
            ["Tastiera"] = "Keyboard",
            ["Ambiente 360°"] = "360° Environment",
            ["Esci 360°"] = "Exit 360°",
            ["+ Nuovo Schermo (1/4)"] = "+ New Screen (1/4)",
            ["Consenti accesso"] = "Allow Access",
            ["Apertura foto…"] = "Opening photo…",
            ["Accesso galleria richiesto"] = "Gallery access required",
            ["Carica Video"] = "Upload Video",
            ["Carica Video dal Telefono"] = "Upload Video from Phone",
            ["Consenti Accesso Video"] = "Allow Video Access",
            ["Ricerca video sul telefono…"] = "Searching phone videos…",
            ["Seleziona un video dal telefono per caricarlo e riprodurlo in 360°."] = "Select a video from your phone to load and play in 360°.",
            ["Accedi"] = "Sign In",
            ["Caricamento catalogo Sketchfab…"] = "Loading Sketchfab catalog…",
            ["Ricerca modelli 3D su Sketchfab…"] = "Searching 3D models on Sketchfab…",
            ["Nessun modello disponibile."] = "No models available.",
            ["Torna ai modelli"] = "Back to models",
            ["Account Sketchfab"] = "Sketchfab Account",
            ["Stato: Non connesso"] = "Status: Not connected",
            ["Recupera Token (Browser)"] = "Get Token (Browser)",
            ["Incolla dagli appunti"] = "Paste from clipboard",
            ["Digita con tastiera"] = "Type with keyboard",
            ["Torna al catalogo"] = "Back to catalog",
            ["Disconnetti account"] = "Disconnect account",
            ["Verifica token Sketchfab in corso…"] = "Verifying Sketchfab token…",
            ["Pagina Sketchfab aperta nel Browser VR: accedi, copia l'API Token e tocca 'Incolla dagli appunti'."] = "Sketchfab opened in VR Browser: sign in, copy your API Token and tap 'Paste from clipboard'.",
            ["Apri Chrome (App Telefono) e visita sketchfab.com/settings/password per copiare il token."] = "Open Chrome (Phone Apps) and visit sketchfab.com/settings/password to copy your token.",
            ["Elimina"] = "Delete",
            ["Predefiniti"] = "Built-in",
            ["Rilascia per spostare o trascina nel cestino"] = "Drop to place or drag to trash",
            ["Trascina un'icona per spostarla o eliminala nel cestino"] = "Tap an icon to move it or drop it in trash",
            ["App di sistema"] = "System Apps",
            ["Ambienti predefiniti"] = "Built-in Environments",
        };
    }

    // Keeps any UI TMP_Text bound to AppLocalization so language switches update open panels live.
    [DisallowMultipleComponent]
    public sealed class M3LocalizedText : MonoBehaviour
    {
        TMP_Text m_Target;
        string m_Source;
        bool m_Subscribed;

        void EnsureSubscribed()
        {
            if (m_Subscribed)
                return;
            m_Subscribed = true;
            AppLocalization.Changed += OnLanguageChanged;
        }

        void Unsubscribe()
        {
            if (!m_Subscribed)
                return;
            m_Subscribed = false;
            AppLocalization.Changed -= OnLanguageChanged;
        }

        void OnEnable()
        {
            EnsureSubscribed();
            Apply();
        }

        void OnDisable() => Unsubscribe();

        void OnDestroy() => Unsubscribe();

        void OnLanguageChanged(AppLanguage _)
        {
            if (this == null || m_Target == null)
            {
                Unsubscribe();
                return;
            }
            Apply();
        }

        public void Apply()
        {
            if (m_Target != null && m_Source != null)
                m_Target.text = AppLocalization.Translate(m_Source);
        }

        public static void Bind(TMP_Text target, string sourceText)
        {
            if (target == null)
                return;
            var loc = target.GetComponent<M3LocalizedText>();
            if (loc == null)
                loc = target.gameObject.AddComponent<M3LocalizedText>();
            loc.m_Target = target;
            loc.m_Source = sourceText ?? "";
            loc.EnsureSubscribed();
            loc.Apply();
        }

        public static void AttachToHierarchy(Transform root)
        {
            if (root == null)
                return;
            var iconFont = M3Assets.Instance != null ? M3Assets.Instance.Icons : null;
            var texts = root.GetComponentsInChildren<TMP_Text>(includeInactive: true);
            for (var i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null || (iconFont != null && t.font == iconFont))
                    continue;
                if (string.IsNullOrWhiteSpace(t.text) || t.GetComponent<M3LocalizedText>() != null)
                    continue;
                Bind(t, t.text);
            }
        }
    }
}
