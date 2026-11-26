using System;
using System.Collections.Generic;
using System.Globalization;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class ItalianStrings
    {
        private static readonly string[] Weekdays =
        {
            "Domenica", "Luned\u00EC", "Marted\u00EC", "Mercoled\u00EC", "Gioved\u00EC", "Venerd\u00EC", "Sabato"
        };

        private static readonly string[] Months =
        {
            "gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno",
            "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre"
        };

        public const string EyebrowApps = "APP";
        public const string EyebrowControls = "CONTROLLI";
        public const string EyebrowChannels = "CANALI";
        public const string EyebrowReorder = "RIORDINA";

        public const string ControlsHeader = "CONTROLLI";
        public const string WallpapersTitle = "Sfondi";
        public const string WallpaperPickerHint = "OK per applicare \u00B7 Indietro per chiudere";
        public const string WallpaperOffName = "Nessuno";
        public const string WallpaperSeasonalName = "Foto stagionali";

        public const string AllAppsHint = "Tutte le app \u00B7 OK per aprire \u00B7 Indietro per tornare";
        public const string LoadingAppsText = "Caricamento app\u2026";
        public const string EmptyAppsText = "Nessuna app trovata.";
        public const string EmptyAppsFromTvText = "La TV ha restituito un elenco app vuoto.";
        public const string RetryOkHint = "Premi OK per riprovare.";
        public const string NoDockAppsTitle = "Nessuna app nella Home";
        public const string LoadingChannelsHint = "Caricamento canali\u2026";
        public const string NoChannelsFoundHint = "Nessun canale trovato \u00B7 Indietro per tornare";

        public const string SmartHubBackToast = "Per Smart Hub: Impostazioni, poi Samsung Home";
        public const string OrderSavedToast = "Ordine salvato";
        public const string AddedToHomeToast = "Aggiunta alla Home";
        public const string RemovedFromHomeToast = "Rimossa dalla Home";
        public const string BlockedOnHomeToast = "Non disponibile per la Home";
        public const string MaxHomeAppsToast = "La Home contiene al massimo 9 app";
        public const string AddedToChannelsToast = "Aggiunto ai canali";
        public const string RemovedFromChannelsToast = "Rimosso dai canali";
        public const string MaxChannelsToast = "Al massimo 8 canali";
        public const string RefreshingAppsToast = "Aggiornamento app\u2026";
        public const string RefreshAppsFailedToast = "Impossibile aggiornare le app";
        public const string StoreLaunchFailedToast = "Impossibile aprire l'App Store";
        public const string NoFamilyPhotosToast = "Nessuna foto di famiglia installata";
        public const string FamilyCarouselOnToast = "Carosello foto: acceso \u00B7 45 s";
        public const string FamilyCarouselOffToast = "Carosello foto: spento";
        public const string ChannelBridgeUnreachableToast = "Bridge canali non raggiungibile";
        public const string ChannelReadFailedToast = "Impossibile leggere i canali";

        public static readonly IReadOnlyList<UtilButtonItem> UtilButtons = new[]
        {
            new UtilButtonItem("all", "Tutte le app"),
            new UtilButtonItem("store", "App Store"),
            new UtilButtonItem("controls", "Impostazioni")
        };

        // HDMI 1-4 removed per native port decision.
        public static readonly IReadOnlyList<ControlMenuItem> ControlItems = new[]
        {
            new ControlMenuItem("tv", "TV", "Antenna", "icons/tv.png"),
            new ControlMenuItem("ambient", "Ambient", string.Empty, "icons/ambient.png"),
            new ControlMenuItem("wifi", "Wi-Fi", string.Empty, "icons/wifi-on.png"),
            new ControlMenuItem("settings", "Impostazioni TV", string.Empty, "icons/gear.png"),
            new ControlMenuItem("edit", "Modifica Home", string.Empty, "icons/edit.png"),
            new ControlMenuItem("channels", "Modifica canali", string.Empty, "icons/tv.png"),
            new ControlMenuItem("wall", "Sfondo", string.Empty, "icons/wallpaper.png"),
            new ControlMenuItem("theme", "Tema", string.Empty, "icons/theme.png"),
            new ControlMenuItem("refresh", "Aggiorna app", string.Empty, "icons/refresh.png"),
            new ControlMenuItem("family-carousel", "Carosello foto", string.Empty, "icons/theme.png"),
            new ControlMenuItem("home", "Samsung Home", string.Empty, "icons/home.png")
        };

        public static List<ControlMenuItem> VisibleControlItems(bool hasFamilyPhotos)
        {
            var list = new List<ControlMenuItem>(ControlItems.Count);
            for (var i = 0; i < ControlItems.Count; i++)
            {
                if (ControlItems[i].Key == "family-carousel" && !hasFamilyPhotos) continue;
                list.Add(ControlItems[i]);
            }
            return list;
        }

        public static string ControlSubtitle(ControlMenuItem item, NetworkSnapshot net, bool familyCarouselOn)
        {
            if (item == null) return string.Empty;
            if (item.Key == "wifi")
            {
                if (net == null) return "Verifica\u2026";  // only while the probe runs; Unknown falls through to "Non connesso"
                if (net.Kind == NetworkKind.WiFi)
                {
                    return "\u2713 " + (string.IsNullOrEmpty(net.WifiSsid) ? "Connesso" : net.WifiSsid);
                }
                return net.Kind == NetworkKind.Ethernet ? "Ethernet" : "Non connesso";
            }
            if (item.Key == "family-carousel")
            {
                return familyCarouselOn ? "\u2713 Acceso \u00B7 45 s" : "Spento";
            }
            return item.DefaultSub;
        }

        public static string GreetingForHour(int hour)
        {
            if (hour < 12) return "Buongiorno";
            if (hour < 18) return "Buon pomeriggio";
            return "Buonasera";
        }

        public static string FormatTime(DateTime now) => now.ToString("HH:mm", CultureInfo.InvariantCulture);

        public static string FormatDate(DateTime now)
        {
            var weekday = Weekdays[(int)now.DayOfWeek];
            var month = Months[now.Month - 1];
            return weekday + " " + now.Day.ToString(CultureInfo.InvariantCulture) + " " + month;
        }

        public static string EditHomeHint(int dockCount)
        {
            return "Modifica Home \u00B7 OK aggiunge o rimuove \u00B7 " + dockCount + "/" + AppConstants.MaxDock +
                   " app \u00B7 Nella Home tieni premuto OK su un'app per spostarla \u00B7 Indietro per finire";
        }

        public static string ChannelEditHint(int savedCount, int pageNumber, int totalPages)
        {
            return "Modifica canali \u00B7 OK aggiunge o rimuove \u00B7 " + savedCount + "/" + AppConstants.MaxChannels +
                   " salvati \u00B7 CH +/\u2212 cambia pagina \u00B7 Indietro per finire \u00B7 " + pageNumber + "/" + totalPages;
        }

        public static string LaunchFailedToast(string appName, string detail = null)
        {
            if (string.IsNullOrEmpty(detail)) return "Impossibile aprire " + appName;
            return "Impossibile aprire " + appName + ": " + detail;
        }

        public static string TuneFailedToast(string channelName)
        {
            return "Impossibile sintonizzare " + channelName;
        }

        public static string ThemeChangedToast(string themeName)
        {
            return "Tema: " + themeName;
        }

        public static string WallpaperChangedToast(string wallpaperName)
        {
            return "Sfondo: " + wallpaperName;
        }
    }
}
