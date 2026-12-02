using System;
using System.Collections.Generic;

namespace EOSAT1
{
    /// <summary>
    /// English / French text for the VR interface (N1). One table: key -> { English, French }.
    /// Loc.T("key") returns the text in the current language; Loc.Changed tells the panels to refresh.
    /// The French is a first draft for Jack to review. Data values from the simulator (mode names such as
    /// NOMINAL or SAFE) are shown as received and are not translated.
    /// </summary>
    public static class Loc
    {
        public static bool French { get; private set; }
        public static event Action Changed;

        public static void SetFrench(bool french)
        {
            if (French == french) return;
            French = french;
            AppSettings.Current.language = french ? "fr" : "en";
            AppSettings.Current.Save();
            if (Changed != null) Changed();
        }

        /// <summary>Take the language from the saved settings (called once when the interface starts).</summary>
        public static void LoadFromSettings()
        {
            French = AppSettings.Current.language == "fr";
        }

        public static string T(string key)
        {
            string[] v;
            if (VrLook.Current.shortWording && Short.TryGetValue(key, out v)) return French ? v[1] : v[0];
            if (Table.TryGetValue(key, out v)) return French ? v[1] : v[0];
            return key;
        }

        /// <summary>
        /// Shorter wording for the panels (24 Nov 2026), used while "Short wording" is on in the look settings
        /// (Assets/Resources/EOSAT1 VR Look). Same meaning in fewer words; the full texts in Table stay as they were
        /// and come back when the switch is off. Menu tab names are never shortened. To change one text, edit it here.
        /// </summary>
        static readonly Dictionary<string, string[]> Short = new Dictionary<string, string[]>
        {
            { "plot_title",      new[] { "Spin rate  \u00b7  deg/s", "Rotation  \u00b7  deg/s" } },
            { "plot_units",      new[] { "from the data", "selon les données" } },
            { "plot_window",     new[] { "last {0:0} s", "{0:0} dernières s" } },
            { "st_wing_power",   new[] { "{0:0.0} W", "{0:0.0} W" } },
            { "st_power_val",    new[] { "{0:0.0} W made  \u00b7  {1:0.0} W used", "{0:0.0} W produits  \u00b7  {1:0.0} W consommés" } },
            { "move_mode",       new[] { "Free move:  {0}", "Déplacement libre :  {0}" } },
            { "distance_stick",  new[] { "(left stick)", "(manche gauche)" } },
            { "view_3_hint",     new[] { "Left stick: move round the spacecraft", "Manche gauche : tourner autour du satellite" } },
            { "track_ready",     new[] { "Client's ground track (live sim only):", "Trace au sol du client (direct seulement) :" } },
            { "track_live_only", new[] { "Shown here while the live simulation runs.", "Affichée ici pendant la simulation en direct." } },
            { "track_snap_wait", new[] { "Loading the page...", "Chargement de la page..." } },
            { "track_snap_at",   new[] { "Updated {0}  \u00b7  every {1} s", "Mise à jour {0}  \u00b7  toutes les {1} s" } },
        };

        public static string T(string key, params object[] args)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, T(key), args);
        }

        /// <summary>All keys (used by the tests to check that every text has both languages).</summary>
        public static IEnumerable<string> Keys { get { return Table.Keys; } }
        public static string English(string key) { return Table[key][0]; }
        public static string FrenchText(string key) { return Table[key][1]; }

        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            // ---- tabs and general
            { "tab_views",   new[] { "Views", "Vues" } },
            { "tab_time",    new[] { "Time", "Temps" } },
            { "tab_show",    new[] { "Show", "Afficher" } },
            { "tab_info",    new[] { "Info", "Info" } },
            { "close",       new[] { "Close", "Fermer" } },
            { "menu_btn",    new[] { "Menu", "Menu" } },
            { "warn_unusual", new[] { "Unusual data: {0}", "Données inhabituelles : {0}" } },
            { "pl_alt",      new[] { "altitude {0} km (expected {1}-{2})", "altitude {0} km (attendu {1}-{2})" } },
            { "pl_lat",      new[] { "latitude {0}° (beyond ±90)", "latitude {0}° (au-delà de ±90)" } },
            { "pl_lon",      new[] { "longitude {0}° (beyond ±180)", "longitude {0}° (au-delà de ±180)" } },
            { "pl_speed",    new[] { "speed {0} km/s (expected {1}-{2})", "vitesse {0} km/s (attendu {1}-{2})" } },
            { "pl_jump",     new[] { "position jumped {0} km in {1} s", "position décalée de {0} km en {1} s" } },
            { "pl_rate",     new[] { "spin rate {0} deg/s (above {1})", "vitesse de rotation {0} deg/s (plus de {1})" } },
            { "pl_power",    new[] { "power {0} W made / {1} W used (outside 0-{2})", "puissance {0} W produits / {1} W consommés (hors 0-{2})" } },
            { "pl_battery",  new[] { "battery {0} % (outside 0-100)", "batterie {0} % (hors 0-100)" } },
            { "pl_fraction", new[] { "wing {0} at {1} % (outside 0-100, shown clamped)", "panneau {0} à {1} % (hors 0-100, affiché borné)" } },
            { "pl_ecl_sun",  new[] { "eclipse flag set while the spacecraft is in sunlight", "éclipse signalée alors que le satellite est au soleil" } },
            { "pl_ecl_shadow", new[] { "no eclipse flag while the spacecraft is in the Earth's shadow", "pas d'éclipse signalée alors que le satellite est dans l'ombre de la Terre" } },
            { "quality_btn", new[] { "Quality: {0}", "Qualité : {0}" } },
            { "quality_high", new[] { "High", "Haute" } },
            { "quality_medium", new[] { "Medium", "Moyenne" } },
            { "quality_low", new[] { "Low", "Basse" } },
            { "quality_auto", new[] { "(auto)", "(auto)" } },
            { "net_line",    new[] { "Network: {0}   cloud (ops.c2o.live): {1}", "Réseau : {0}   nuage (ops.c2o.live) : {1}" } },
            { "net_none",    new[] { "none", "aucun" } },
            { "net_checking", new[] { "checking...", "vérification..." } },
            { "net_ok",      new[] { "reachable", "joignable" } },
            { "net_down",    new[] { "NOT reachable (no internet, or the network blocks it)", "NON joignable (pas d'internet, ou le réseau le bloque)" } },
            { "logs_fallback", new[] { "The app folder is read-only: logs and reports are saved in {0}", "Le dossier de l'app est en lecture seule : journaux et rapports enregistrés dans {0}" } },
            { "menu_short",  new[] { "Menu", "Menu" } },
            { "menu_btn_close", new[] { "Close menu", "Fermer le menu" } },
            { "menu_btn_desktop", new[] { "Menu (Tab)", "Menu (Tab)" } },
            { "controllers", new[] { "Controllers: {0}", "Manettes : {0}" } },
            { "controllers_none", new[] { "Controllers: none seen yet", "Manettes : aucune détectée" } },
            { "back",        new[] { "Back", "Retour" } },
            { "on",          new[] { "ON", "OUI" } },
            { "off",         new[] { "OFF", "NON" } },
            { "title",       new[] { "EOSAT-1", "EOSAT-1" } },

            // ---- views
            { "view_0",      new[] { "Facing Earth", "Face à la Terre" } },
            { "view_1",      new[] { "Fixed Panels", "Panneaux fixes" } },
            { "view_2",      new[] { "Fixed Camera", "Caméra fixe" } },
            { "view_3",      new[] { "Free Move", "Déplacement libre" } },
            { "view_4",      new[] { "Facing Sun", "Face au Soleil" } },
            { "view_0_hint", new[] { "Above the spacecraft, looking down to the Earth", "Au-dessus du satellite, on regarde la Terre" } },
            { "view_1_hint", new[] { "Fixed to the spacecraft, on the side opposite the camera, square to the solar panels", "Fixé au satellite, du côté opposé à la caméra, face aux panneaux solaires" } },
            { "view_2_hint", new[] { "Fixed to the spacecraft, looking straight at its camera", "Fixé au satellite, face à sa caméra" } },
            { "view_3_hint", new[] { "Move round the spacecraft with the left stick", "Tournez autour du satellite avec le manche gauche" } },
            { "view_4_hint", new[] { "Looking past the spacecraft to the Sun", "On regarde le Soleil au-delà du satellite" } },
            { "closer",      new[] { "Closer", "Plus près" } },
            { "further",     new[] { "Further", "Plus loin" } },
            { "distance",    new[] { "Distance {0:0.0} m", "Distance {0:0.0} m" } },
            { "distance_stick", new[] { "(left stick up / down)", "(manche gauche haut / bas)" } },
            { "recentre",    new[] { "Reset view", "Réinitialiser la vue" } },
            { "move_left",   new[] { "Left", "Gauche" } },
            { "move_right",  new[] { "Right", "Droite" } },
            { "move_up",     new[] { "Up", "Haut" } },
            { "move_down",   new[] { "Down", "Bas" } },
            { "move_round",  new[] { "Move round the spacecraft", "Tourner autour du satellite" } },
            { "move_mode",   new[] { "Free move:  {0}", "Déplacement libre :  {0}" } },
            { "move_steps",  new[] { "IN STEPS", "PAR PAS" } },
            { "move_smooth", new[] { "SMOOTH", "EN CONTINU" } },

            // ---- time
            { "pause",       new[] { "Pause", "Pause" } },
            { "play",        new[] { "Play", "Lecture" } },
            { "restart",     new[] { "Restart", "Début" } },
            { "step_back",   new[] { "Back", "Reculer" } },
            { "step_fwd",    new[] { "Forward", "Avancer" } },
            { "skip_back",   new[] { "Back 1 min", "-1 min" } },
            { "skip_fwd",    new[] { "Forward 1 min", "+1 min" } },
            { "slower",      new[] { "Slower", "Ralentir" } },
            { "faster",      new[] { "Faster", "Accélérer" } },
            { "speed",       new[] { "Speed x{0:0.##}", "Vitesse x{0:0.##}" } },
            { "live",        new[] { "LIVE", "DIRECT" } },
            { "go_live",     new[] { "Go to live", "Retour au direct" } },
            { "live_now",    new[] { "Showing live data", "Données en direct" } },
            { "reviewing",   new[] { "Reviewing an earlier moment", "Relecture d'un moment antérieur" } },
            { "file_replay", new[] { "Replaying a recording", "Lecture d'un enregistrement" } },
            { "paused",      new[] { "PAUSED", "EN PAUSE" } },
            { "timeline",    new[] { "Timeline (drag, or stick left / right)", "Ligne du temps (glisser, ou manche gauche / droite)" } },
            { "recordings",  new[] { "Recordings", "Enregistrements" } },
            { "no_recordings", new[] { "No recorded sessions yet. A live session is recorded automatically.", "Aucune session enregistrée. Une session en direct est enregistrée automatiquement." } },
            { "back_to_source", new[] { "Back to the data source", "Retour à la source de données" } },
            { "recording_to", new[] { "Recording this session", "Session en cours d'enregistrement" } },
            { "time_at",     new[] { "{0} UTC   T+{1}", "{0} UTC   T+{1}" } },
            { "marker_antenna", new[] { "Antenna out", "Antenne sortie" } },
            { "marker_wing", new[] { "Wing out", "Panneau déployé" } },
            { "marker_ecl_in", new[] { "Eclipse starts", "Début d'éclipse" } },
            { "marker_ecl_out", new[] { "Eclipse ends", "Fin d'éclipse" } },
            { "next_event",  new[] { "Next event", "Événement suivant" } },
            { "prev_event",  new[] { "Previous event", "Événement précédent" } },

            // ---- show / hide
            { "show_body_axes",  new[] { "Spacecraft axes", "Axes du satellite" } },
            { "show_earth_axes", new[] { "Earth axes", "Axes de la Terre" } },
            { "show_earth_vec",  new[] { "Arrow to Earth", "Flèche vers la Terre" } },
            { "show_sun_vec",    new[] { "Arrow to Sun", "Flèche vers le Soleil" } },
            { "show_orbit",      new[] { "Orbit line", "Ligne d'orbite" } },
            { "show_status",     new[] { "Status panel", "Panneau d'état" } },
            { "show_plot",       new[] { "Spin-rate plot", "Graphique de rotation" } },
            { "show_track",      new[] { "Ground track", "Trace au sol" } },
            { "show_labels",     new[] { "Labels", "Étiquettes" } },
            { "show_stars",      new[] { "Stars", "Étoiles" } },
            { "hide_all",        new[] { "Hide all extras", "Tout masquer" } },
            { "show_all",        new[] { "Show all", "Tout afficher" } },
            { "track_waiting",   new[] { "Ground track: no link set (groundTrackUrl in eosat1_settings.json)", "Trace au sol : aucun lien défini (groundTrackUrl dans eosat1_settings.json)" } },
            { "track_ready",     new[] { "The client's ground track (live sim only):", "Trace au sol du client (simulation en direct seulement) :" } },
            { "track_live_only", new[] { "Available only while the live simulation runs. Press \"Open in browser\" on this panel to show it in the PC browser; in the headset, look at it through the desktop view of the headset link (Quest Link / Air Link, or SteamVR).",
                                         "Disponible seulement pendant la simulation en direct. Appuyez sur « Ouvrir dans le navigateur » sur ce panneau pour l'afficher dans le navigateur du PC ; dans le casque, regardez-la par la vue Bureau du lien du casque (Quest Link / Air Link, ou SteamVR)." } },
            { "track_open",      new[] { "Ground Track: Fullscreen", "Trace au sol : plein écran" } },
            { "track_browser",   new[] { "Open in browser", "Ouvrir dans le navigateur" } },
            { "track_swap",      new[] { "Ground Track: {0}", "Trace au sol : {0}" } },
            { "track_to_map",    new[] { "MAP", "CARTE" } },
            { "track_to_page",   new[] { "CLIENT PAGE", "PAGE CLIENT" } },
            { "track_page_live_only", new[] { "The client's page always shows the LIVE simulator, not this data", "La page du client montre toujours le simulateur EN DIRECT, pas ces données" } },
            { "track_own",       new[] { "Drawn from the data: path so far (bright), next orbit (faint), ground stations (green = in contact)", "D'après les données : trajet parcouru (vif), prochaine orbite (pâle), stations sol (vert = en contact)" } },
            { "track_not_live",  new[] { "The ground track is from the client's live simulation only, so it is not available for the sample file or a recorded session. Choose the live data (Info > Data link) to see it.",
                                         "La trace au sol vient seulement de la simulation en direct du client : elle n'est pas disponible avec le fichier d'exemple ou une session enregistrée. Choisissez les données en direct (Info > Lien de données) pour la voir." } },
            { "track_opened",    new[] { "Ground track opened in the PC browser.", "Trace au sol ouverte dans le navigateur du PC." } },
            { "track_snap_wait", new[] { "Taking a picture of the page...", "Capture de la page en cours..." } },
            { "track_snap_at",   new[] { "Picture of the page at {0} (refreshed every {1} s)", "Capture de la page à {0} (actualisée toutes les {1} s)" } },
            { "track_snap_fail", new[] { "No picture: {0}", "Pas de capture : {0}" } },
            // why there is no picture, in plain words (27 Nov 2026)
            { "track_r_off",     new[] { "The picture of the page is switched off. To show it: Info > Ground track > Picture.",
                                         "La capture de la page est désactivée. Pour l'afficher : Info > Trace au sol > Capture." } },
            { "track_r_noedge",  new[] { "Microsoft Edge is not installed on this PC, and it is needed to take the picture.",
                                         "Microsoft Edge n'est pas installé sur ce PC ; il est nécessaire pour prendre la capture." } },
            { "track_r_offline", new[] { "the ground track website did not answer. Check the internet connection.",
                                         "le site de la trace au sol ne répond pas. Vérifiez la connexion Internet." } },
            { "track_r_http",    new[] { "the ground track website is not available right now (error {0}). The client's live simulation may be off.",
                                         "le site de la trace au sol n'est pas disponible pour l'instant (erreur {0}). La simulation du client est peut-être arrêtée." } },
            { "track_r_timeout", new[] { "the page took more than {0} s to load. Trying again shortly.",
                                         "la page a mis plus de {0} s à se charger. Nouvel essai sous peu." } },
            { "track_r_nopic",   new[] { "Edge opened the page but made no picture. Trying again shortly.",
                                         "Edge a ouvert la page sans produire de capture. Nouvel essai sous peu." } },
            { "track_r_other",   new[] { "an unexpected problem ({0}). Trying again shortly.",
                                         "un problème inattendu ({0}). Nouvel essai sous peu." } },
            { "track_pic_btn",   new[] { "Picture on this panel:  {0}", "Capture sur ce panneau :  {0}" } },

            // ---- status panel
            { "status",      new[] { "Status", "État" } },
            { "st_position", new[] { "Over the Earth", "Au-dessus de la Terre" } },
            { "st_lat",      new[] { "Lat", "Lat" } },
            { "st_lon",      new[] { "Lon", "Lon" } },
            { "st_alt",      new[] { "Alt", "Alt" } },
            { "st_sunlight", new[] { "Sunlight", "Éclairage" } },
            { "st_in_sun",   new[] { "IN SUNLIGHT", "AU SOLEIL" } },
            { "st_eclipse",  new[] { "IN ECLIPSE", "EN ÉCLIPSE" } },
            { "st_penumbra", new[] { "PARTIAL SHADOW", "PÉNOMBRE" } },
            { "st_ecl_for",  new[] { "for {0}", "depuis {0}" } },
            { "st_wing",     new[] { "Wing {0}", "Panneau {0}" } },          // e.g. "Wing -Y (ICD +Y)": kept short so it fits one line
            { "st_deployed_pct", new[] { "{0:0} % deployed", "déployé à {0:0} %" } },
            { "st_antenna",  new[] { "Antenna", "Antenne" } },
            { "st_ant_out",  new[] { "DEPLOYED", "DÉPLOYÉE" } },
            { "st_ant_in",   new[] { "NOT DEPLOYED", "NON DÉPLOYÉE" } },
            { "st_ant_jam",  new[] { "JAMMED - not deployed", "BLOQUÉE - non déployée" } },
            { "st_aocs",     new[] { "Attitude mode", "Mode d'attitude" } },
            { "st_mission",  new[] { "Mission mode", "Mode de mission" } },
            { "st_contact",  new[] { "Ground contact", "Contact sol" } },
            // mission.in_contact / mission.ground_station (27 Nov 2026): is the spacecraft in a ground-station pass
            { "st_gs",          new[] { "Ground station", "Station au sol" } },
            { "st_gs_in",       new[] { "IN CONTACT ({0})", "EN CONTACT ({0})" } },
            { "st_gs_in_any",   new[] { "IN CONTACT", "EN CONTACT" } },
            { "st_gs_out",      new[] { "NO CONTACT", "PAS DE CONTACT" } },
            { "st_gs_unknown",  new[] { "unknown: no data coming in", "inconnu : aucune donnée reçue" } },
            { "st_no_contact", new[] { "none", "aucun" } },
            { "st_no_data",  new[] { "no data yet", "pas encore de données" } },
            { "st_not_sent", new[] { "not in the data", "absent des données" } },
            { "st_power",    new[] { "Solar power", "Énergie solaire" } },
            { "st_power_off", new[] { "power channel off", "canal d'énergie désactivé" } },
            { "st_power_val", new[] { "{0:0.0} W made, {1:0.0} W used", "{0:0.0} W produits, {1:0.0} W consommés" } },
            { "st_battery",  new[] { "\nbattery {0:0} %", "\nbatterie {0:0} %" } },
            { "st_wing_power", new[] { "solar power {0:0.0} W", "puissance {0:0.0} W" } },
            { "warn_data",   new[] { "DATA WARNING", "ALERTE DONNÉES" } },
            { "warn_stale",  new[] { "No new data for {0:0} s. The display may be out of date.", "Aucune nouvelle donnée depuis {0:0} s. L'affichage peut être périmé." } },
            { "warn_disconnected", new[] { "No connection to the data source.", "Aucune connexion à la source de données." } },
            { "warn_bad",    new[] { "Unreadable data is being skipped.", "Des données illisibles sont ignorées." } },
            { "warn_waiting", new[] { "Connected. Waiting for the first data.", "Connecté. En attente des premières données." } },
            { "warn_jam",    new[] { "ANTENNA JAMMED", "ANTENNE BLOQUÉE" } },

            // ---- plot
            { "plot_title",  new[] { "Spin rate (angular rate, deg/s)", "Vitesse de rotation (vitesse angulaire, deg/s)" } },
            { "plot_waiting", new[] { "No data yet: connect a source\n(Menu > Info > Data link)", "Pas encore de données : connectez une source\n(Menu > Info > Lien de données)" } },
            { "plot_units",  new[] { "body rates from the data, deg/s", "vitesses du satellite selon les données, deg/s" } },
            { "orbit2d_title", new[] { "2D orbit view", "Vue orbitale 2D" } },
            { "orbit2d_met",   new[] { "MET {0} s", "MET {0} s" } },
            { "orbit2d_waiting", new[] { "Waiting for telemetry...", "En attente de télémétrie..." } },
            { "show_orbit2d",  new[] { "2D orbit view", "Vue orbitale 2D" } },
            { "show_mission",  new[] { "Mission data column", "Colonne données mission" } },
            { "mission_data_btn", new[] { "Mission data (2D view)", "Données mission (vue 2D)" } },
            { "mission_data_close", new[] { "Hide mission data", "Masquer données mission" } },
            { "plot_about",  new[] { "about {0}", "autour de {0}" } },
            { "plot_total",  new[] { "total", "total" } },
            { "plot_window", new[] { "last {0:0} s of data", "{0:0} dernières secondes" } },
            { "plot_none",   new[] { "The data has no spin rate.", "Les données n'ont pas de vitesse de rotation." } },

            // ---- reference vectors
            { "vec_earth",   new[] { "Earth", "Terre" } },
            { "vec_station", new[] { "Ground station: {0}", "Station sol : {0}" } },
            { "vec_earth_nocontact", new[] { "Earth (no ground station)", "Terre (pas de station sol)" } },
            { "vec_sun",     new[] { "Sun", "Soleil" } },

            // ---- info page
            { "language",    new[] { "Language", "Langue" } },
            { "help",        new[] { "Controls", "Commandes" } },
            // ---- start page (25 Nov 2026)
            { "home_sub",       new[] { "Mission visualization in VR", "Visualisation de mission en RV" } },
            { "home_start",     new[] { "START", "DÉMARRER" } },
            { "home_sample",    new[] { "Sample data", "Données d'exemple" } },
            { "home_live",      new[] { "Live (cloud)", "Direct (nuage)" } },
            { "home_controls",  new[] { "CONTROLS", "COMMANDES" } },
            { "home_tutorial",  new[] { "TUTORIAL", "TUTORIEL" } },
            { "home_mission",   new[] { "MISSION", "MISSION" } },
            { "home_return",    new[] { "Return to home", "Retour à l'accueil" } },
            // ---- control names (ControlNames, 27 Nov 2026): what is printed on the controller, or the PC key
            { "btn_menu",          new[] { "Menu", "Menu" } },
            { "btn_system",        new[] { "System", "Système" } },
            { "btn_grip_l",        new[] { "left grip", "gâchette latérale gauche" } },
            { "btn_grip_r",        new[] { "right grip", "gâchette latérale droite" } },
            { "btn_trigger_l",     new[] { "left trigger", "gâchette gauche" } },
            { "btn_trigger_r",     new[] { "right trigger", "gâchette droite" } },
            { "btn_pinch",         new[] { "pinch", "pincement" } },
            { "btn_stick_l",       new[] { "left stick", "manche gauche" } },
            { "btn_stick_r",       new[] { "right stick", "manche droit" } },
            { "btn_stick_click_l", new[] { "left stick press", "appui sur le manche gauche" } },
            { "btn_stick_click_r", new[] { "right stick press", "appui sur le manche droit" } },
            { "btn_pad_l",         new[] { "left trackpad", "pavé tactile gauche" } },
            { "btn_pad_r",         new[] { "right trackpad", "pavé tactile droit" } },
            { "btn_pad_click_l",   new[] { "left trackpad press", "appui sur le pavé gauche" } },
            { "btn_pad_click_r",   new[] { "right trackpad press", "appui sur le pavé droit" } },
            { "btn_click",         new[] { "click", "clic" } },

            // ---- interactive tutorial (27 Nov 2026; fully hands-on since 29 Nov 2026: no demo, every step is the user's)
            { "tut_header",        new[] { "Tutorial  \u00b7  step {0} of {1}", "Tutoriel  \u00b7  étape {0} sur {1}" } },
            { "tut_done",          new[] { "Well done!", "Bravo !" } },
            { "tut_done_item",     new[] { "(done)", "(fait)" } },
            { "tut_back",          new[] { "Previous", "Précédent" } },
            { "tut_skip",          new[] { "Skip", "Passer" } },
            { "tut_exit",          new[] { "Exit tutorial", "Quitter le tutoriel" } },
            { "tut_next",          new[] { "Next", "Suivant" } },
            { "tut_finish",        new[] { "Finish", "Terminer" } },
            { "tut_press_hs",      new[] { "point at \"{0}\" and press the {1}", "visez « {0} » et appuyez sur la {1}" } },
            { "tut_press_pc",      new[] { "click \"{0}\"", "cliquez sur « {0} »" } },
            { "tut_hint_menu",     new[] { "The menu is closed: press {0} to open it.", "Le menu est fermé : appuyez sur {0} pour l'ouvrir." } },
            { "tut_hint_tab",      new[] { "Go to the {0} page of the menu.", "Allez à la page {0} du menu." } },
            { "tut_g_open",        new[] { "open", "ouvrir" } },
            { "tut_g_close",       new[] { "close", "fermer" } },
            { "tut_g_switch",      new[] { "switch", "basculer" } },

            { "tut_menu_open_title",  new[] { "Open the menu", "Ouvrir le menu" } },
            { "tut_menu_open_try",    new[] { "Press {0} to open the menu.", "Appuyez sur {0} pour ouvrir le menu." } },
            { "tut_menu_close_title", new[] { "Close the menu", "Fermer le menu" } },
            { "tut_menu_close_try",   new[] { "Now press {0} again to close the menu.", "Appuyez de nouveau sur {0} pour fermer le menu." } },

            { "tut_views_title",   new[] { "Change views", "Changer de vue" } },
            { "tut_views_try",     new[] { "Change the view twice with the {0} or the {1} (or a view button on the Views page of the menu).", "Changez deux fois de vue avec la {0} ou la {1} (ou un bouton de vue de la page Vues du menu)." } },
            { "tut_views_try_pc",  new[] { "Change the view twice with the {0} or {1} key (or a view button on the Views page of the menu).", "Changez deux fois de vue avec la touche {0} ou {1} (ou un bouton de vue de la page Vues du menu)." } },
            { "tut_g_view1",       new[] { "first change", "premier changement" } },
            { "tut_g_view2",       new[] { "second change", "deuxième changement" } },

            { "tut_pause_title",   new[] { "Pause", "Pause" } },
            { "tut_pause_try",     new[] { "Pause the replay: {0}, or press {1} with the menu closed.", "Mettez la relecture en pause : {0}, ou appuyez sur {1} menu fermé." } },
            { "tut_g_paused",      new[] { "paused", "en pause" } },
            { "tut_back_title",    new[] { "Go back in time", "Revenir en arrière" } },
            { "tut_back_try",      new[] { "Go back one data point: {0}.", "Reculez d'un point de données : {0}." } },
            { "tut_g_back",        new[] { "one step back", "un pas en arrière" } },
            { "tut_play_title",    new[] { "Play again", "Reprendre la lecture" } },
            { "tut_play_try",      new[] { "Carry on playing: {0}, or press {1} with the menu closed. (On the live feed, \"{2}\" jumps back to now.)", "Reprenez la lecture : {0}, ou appuyez sur {1} menu fermé. (Avec le flux en direct, « {2} » revient au moment présent.)" } },
            { "tut_g_playing",     new[] { "playing", "en lecture" } },
            { "tut_faster_title",  new[] { "Speed up", "Accélérer" } },
            { "tut_faster_try",    new[] { "Play the replay faster: {0}.", "Accélérez la relecture : {0}." } },
            { "tut_g_faster",      new[] { "faster", "plus vite" } },
            { "tut_slower_title",  new[] { "Slow down", "Ralentir" } },
            { "tut_slower_try",    new[] { "Now play it slower: {0}.", "Ralentissez-la maintenant : {0}." } },
            { "tut_g_slower",      new[] { "slower", "plus lent" } },

            // a switch, taught both ways: {0} = its name, {1} = how to press it
            { "tut_flip_on",       new[] { "Switch \"{0}\" on: {1}.", "Activez « {0} » : {1}." } },
            { "tut_flip_off",      new[] { "Switch \"{0}\" off: {1}.", "Désactivez « {0} » : {1}." } },
            { "tut_flip_back_on",  new[] { "Now switch \"{0}\" back on: {1}.", "Réactivez maintenant « {0} » : {1}." } },
            { "tut_flip_back_off", new[] { "Now switch \"{0}\" back off: {1}.", "Désactivez maintenant de nouveau « {0} » : {1}." } },
            { "tut_plot_title",    new[] { "Display items: the spin rate plot", "Éléments affichés : le graphique de rotation" } },
            { "tut_stars_title",   new[] { "Display items: the stars", "Éléments affichés : les étoiles" } },

            { "tut_lang_title",    new[] { "English / Français", "English / Français" } },
            { "tut_lang_to",       new[] { "The whole interface speaks English or French. Switch to {0}: {1}.", "Toute l'interface est en anglais ou en français. Passez en {0} : {1}." } },
            { "tut_lang_back",     new[] { "Now switch back to {0}: {1}.", "Revenez maintenant en {0} : {1}." } },
            { "tut_g_lang",        new[] { "language", "langue" } },

            // the panels of the Info page, opened then closed: {0} = the button's name, {1} = how to press it;
            // when closing, {0} = how to press Back, {1} = the back button of the controller / keyboard
            { "tut_controls_title", new[] { "Controls", "Commandes" } },
            { "tut_controls_open", new[] { "\"{0}\" shows a picture of every control, if you ever forget them. Open it: {1}.", "« {0} » montre une image de toutes les commandes, si vous les oubliez. Ouvrez-la : {1}." } },
            { "tut_controls_close_title", new[] { "Close the controls", "Fermer les commandes" } },
            { "tut_controls_close", new[] { "Now close the controls picture: {0}, or press {1}.", "Fermez maintenant l'image des commandes : {0}, ou appuyez sur {1}." } },
            { "tut_link_title",    new[] { "Data link", "Lien de données" } },
            { "tut_link_open",     new[] { "\"{0}\" chooses where the data comes from: the cloud (the client's live simulation) or the sample file (a built-in recording that works with no internet). Open it: {1}.",
                                           "« {0} » choisit la source des données : le nuage (la simulation en direct du client) ou le fichier d'exemple (un enregistrement intégré qui fonctionne sans Internet). Ouvrez-le : {1}." } },
            { "tut_link_close_title", new[] { "Leave the Data link page", "Quitter la page Lien de données" } },
            { "tut_link_close",    new[] { "Now leave the Data link page without changing anything: {0}, or press {1}.", "Quittez maintenant la page Lien de données sans rien changer : {0}, ou appuyez sur {1}." } },
            { "tut_track_title",   new[] { "Ground track", "Trace au sol" } },
            { "tut_track_open",    new[] { "\"{0}\" shows the ground track, large: where EOSAT-1 is over the Earth. Open it: {1}.",
                                           "« {0} » montre en grand la trace au sol : la position d'EOSAT-1 au-dessus de la Terre. Ouvrez-la : {1}." } },
            { "tut_track_close_title", new[] { "Close the ground track", "Fermer la trace au sol" } },
            { "tut_track_close",   new[] { "Now close the ground track: {0}, or press {1}.", "Fermez maintenant la trace au sol : {0}, ou appuyez sur {1}." } },

            { "tut_quality_title", new[] { "Graphics quality", "Qualité graphique" } },
            { "tut_quality_change", new[] { "\"{0}\" sets the graphics quality: lower it if the picture stutters on a slower computer. Change it: {1}.", "« {0} » règle la qualité graphique : baissez-la si l'image saccade sur un ordinateur plus lent. Changez-la : {1}." } },
            { "tut_quality_back_title", new[] { "Put the quality back", "Remettre la qualité" } },
            { "tut_quality_back",  new[] { "Now set it back to {0}: {1} until it says {0}.", "Remettez-la maintenant sur {0} : {1} jusqu'à lire {0}." } },
            { "tut_g_quality",     new[] { "quality", "qualité" } },

            { "tut_fd_title",      new[] { "Flight Director", "Directeur de vol" } },
            { "tut_fd_desc",       new[] { "\"Flight director\" says whether the flight director is there to answer requests (deploying the antenna or a solar wing) sent from the Requests page.", "« Directeur de vol » indique si le directeur de vol est présent pour répondre aux demandes (déployer l'antenne ou un panneau solaire) envoyées depuis la page Demandes." } },
            { "tut_power_title",   new[] { "Power channel", "Canal d'énergie" } },
            { "tut_power_desc",    new[] { "The power channel shows the power made by the solar wings, the power used and the battery, on the status panel.", "Le canal d'énergie montre l'énergie produite par les panneaux solaires, l'énergie consommée et la batterie, sur le panneau d'état." } },
            { "tut_complete_title", new[] { "Tutorial complete", "Tutoriel terminé" } },
            { "tut_complete_info", new[] { "Tutorial complete. You are now ready to use the application.\n\nPress Finish to go back to the start page, with your own settings.", "Tutoriel terminé. Vous êtes prêt à utiliser l'application.\n\nAppuyez sur Terminer pour revenir à la page d'accueil, avec vos propres réglages." } },
            // ---- sound (Info > Sound, 27 Nov 2026)
            { "snd_btn",           new[] { "Sound", "Son" } },
            { "snd_on",            new[] { "Sound:  {0}", "Son :  {0}" } },
            { "snd_amb",           new[] { "Background ambience:  {0}", "Ambiance de fond :  {0}" } },
            { "snd_vol",           new[] { "Volume  {0:0} %", "Volume  {0:0} %" } },
            { "snd_down",          new[] { "Quieter", "Moins fort" } },
            { "snd_up",            new[] { "Louder", "Plus fort" } },
            { "snd_note",          new[] { "A soft tick on each button press, a short warning sound when the data goes bad and a gentle note when it is good again. These settings are kept for next time.",
                                           "Un léger clic à chaque appui sur un bouton, un court son d'alerte quand les données deviennent mauvaises et une note douce quand elles redeviennent bonnes. Ces réglages sont conservés." } },
            { "confirm_leave_q",    new[] { "Are you sure you want to leave the mission?", "Voulez-vous vraiment quitter la mission ?" } },
            { "confirm_leave_note", new[] { "You will go back to the start page.", "Vous reviendrez à la page d'accueil." } },
            { "confirm_leave",      new[] { "Leave", "Quitter" } },
            { "confirm_stay",       new[] { "Stay", "Rester" } },
            { "home_tutorial_title", new[] { "Tutorial", "Tutoriel" } },
            { "home_mission_title",  new[] { "Mission", "Mission" } },
            { "home_mission_text",   new[] {
                "Students and instructors learning mission operations cannot readily see EOSAT-1's orientation, its position over the Earth or whether it is in sunlight, because the SMO Suite shows only numbers.\n\n" +
                "This VR visualization makes the spacecraft's status clear at a glance: its attitude, where it is relative to the Earth and the Sun, eclipse, and whether its solar wings and antenna are deployed, all from the simulator's live telemetry.",
                "Les étudiants et les instructeurs qui apprennent les opérations de mission ne voient pas facilement l'orientation d'EOSAT-1, sa position au-dessus de la Terre ni s'il est au soleil, car la suite SMO n'affiche que des chiffres.\n\n" +
                "Cette visualisation en réalité virtuelle rend l'état du satellite clair d'un coup d'œil : son attitude, sa position par rapport à la Terre et au Soleil, l'éclipse, et le déploiement de ses panneaux solaires et de son antenne, à partir de la télémétrie en direct du simulateur." } },
            { "home_mission_team",   new[] { "Team Artemis3-GP4  \u00b7  GNG1103  \u00b7  University of Ottawa", "Équipe Artemis3-GP4  \u00b7  GNG1103  \u00b7  Université d'Ottawa" } },
            { "menu_hint",      new[] { "{0}  \u00b7  open menu", "{0}  \u00b7  ouvrir le menu" } },
            { "track_above",    new[] { "The ground track is shown above, larger.\n\nPress B, or Back below, to return.", "La trace au sol est affichée au-dessus, en plus grand.\n\nAppuyez sur B, ou Retour ci-dessous, pour revenir." } },
            { "help_above",  new[] { "The controls are shown above.\n\nPress B, or Back below, to return.\n\nPC keyboard: Tab opens and closes this menu.",
                                     "Les commandes sont affichées au-dessus.\n\nAppuyez sur B, ou Retour ci-dessous, pour revenir.\n\nClavier du PC : Tab ouvre et ferme ce menu." } },
            { "data_link",   new[] { "Data link", "Lien de données" } },
            { "performance", new[] { "Frame-rate test", "Test de fluidité" } },
            { "perf_start",  new[] { "Start 10-minute test", "Lancer le test de 10 min" } },
            { "perf_running", new[] { "Test running: {0:0} / {1:0} s", "Test en cours : {0:0} / {1:0} s" } },
            { "perf_done",   new[] { "Test finished. Report saved in vr_logs.", "Test terminé. Rapport enregistré dans vr_logs." } },
            { "axes_named",  new[] { "Spacecraft axes named as: {0}", "Axes du satellite nommés selon : {0}" } },
            { "help_text",   new[] {
                "LEFT controller: move the viewer (menu open or closed)\n" +
                "  Stick left / right: round the spacecraft     up / down: closer / further\n" +
                "  Hold the trigger + stick up / down: over / under the spacecraft\n" +
                "  Menu button, Y, or press the stick: open / close this menu     X: hide / show arrows and axes\n" +
                "RIGHT controller: the menu\n" +
                "  Stick: move the highlight     or point the laser at a button\n" +
                "  A or trigger: press the highlighted button     B: back / close\n" +
                "  Menu closed: A = pause / play, B = back to live     Press the stick: reset the view\n" +
                "GRIPS (both hands): left = previous view, right = next view\n" +
                "Step through the data one point at a time on the Time page.\n" +
                "Other headsets (Index, Vive, WMR): Menu = Menu / System / B button; A, B = the face buttons.\n" +
                "PC keyboard: Tab = menu.",
                "Manette GAUCHE : déplacer le point de vue (menu ouvert ou fermé)\n" +
                "  Manche gauche / droite : tourner autour du satellite     haut / bas : plus près / plus loin\n" +
                "  Gâchette maintenue + manche haut / bas : passer au-dessus / au-dessous du satellite\n" +
                "  Bouton Menu, Y, ou appui sur le manche : ouvrir / fermer ce menu     X : masquer / afficher flèches et axes\n" +
                "Manette DROITE : le menu\n" +
                "  Manche : déplacer la sélection     ou visez un bouton avec le laser\n" +
                "  A ou gâchette : appuyer sur le bouton sélectionné     B : retour / fermer\n" +
                "  Menu fermé : A = pause / lecture, B = retour au direct     Appui sur le manche : réinitialiser la vue\n" +
                "GÂCHETTES LATÉRALES (deux mains) : gauche = vue précédente, droite = vue suivante\n" +
                "Avancer d'un point à la fois dans les données : page Temps.\n" +
                "Autres casques (Index, Vive, WMR) : Menu = bouton Menu / Système / B ; A, B = boutons de face.\n" +
                "Clavier du PC : Tab = menu." } },

            // ---- data link page
            { "dl_source",   new[] { "Source", "Source" } },
            { "dl_cloud",    new[] { "Cloud (wss)", "Nuage (wss)" } },
            { "dl_live",     new[] { "Live (TCP)", "Direct (TCP)" } },
            { "dl_url",      new[] { "WebSocket", "WebSocket" } },
            { "dl_url_note", new[] { "(set in eosat1_settings.json)", "(réglé dans eosat1_settings.json)" } },
            { "dl_sample",   new[] { "Sample file", "Fichier d'exemple" } },
            { "dl_host",     new[] { "Address", "Adresse" } },
            { "dl_port",     new[] { "Port", "Port" } },
            { "dl_connect",  new[] { "Connect", "Connecter" } },
            { "dl_now",      new[] { "Now: {0}", "Actuel : {0}" } },
            { "dl_connected", new[] { "connected", "connecté" } },
            { "dl_not_connected", new[] { "NOT connected", "NON connecté" } },
            { "dl_edit_host", new[] { "Edit address", "Modifier l'adresse" } },
            { "dl_edit_port", new[] { "Edit port", "Modifier le port" } },
            { "dl_saved",    new[] { "Saved. It will be used next time too.", "Enregistré. Sera réutilisé la prochaine fois." } },
            { "dl_bad",      new[] { "That address or port is not valid.", "Adresse ou port non valide." } },
            { "dl_delete",   new[] { "Delete", "Effacer" } },
            { "dl_clear",    new[] { "Clear", "Vider" } },

            // ---- axis names (client, 18 Nov 2026) and deployment requests (ICD issue 2, section 7a)
            { "axes_btn",    new[] { "Axis names: {0}", "Noms des axes : {0}" } },
            { "axes_client", new[] { "client (+Z zenith)", "client (+Z zénith)" } },
            { "frame_flipped", new[] { "WARNING: the camera face points away from the Earth while the data says NADIR. The stream may not be smo-vr/1 (+Z nadir), or the attitude data is wrong.",
                                       "ATTENTION : la face caméra est opposée à la Terre alors que les données indiquent NADIR. Le flux n'est peut-être pas en smo-vr/1 (+Z nadir), ou les données d'attitude sont fausses." } },
            { "fd_present",  new[] { "Flight director", "Directeur de vol" } },
            { "power_channel", new[] { "Power channel", "Canal d'énergie" } },
            { "axes_icd",    new[] { "ICD (+Z nadir)", "ICD (+Z nadir)" } },
            { "requests",    new[] { "Requests", "Demandes" } },
            { "rq_title",    new[] { "Ask the flight director for a deployment. Nothing is commanded from here: the flight director decides.",
                                     "Demander un déploiement au directeur de vol. Rien n'est commandé d'ici : le directeur de vol décide." } },
            { "deploy_antenna",    new[] { "Antenna", "Antenne" } },
            { "deploy_wing_py",    new[] { "Wing (ICD +Y)", "Panneau (ICD +Y)" } },
            { "deploy_wing_my",    new[] { "Wing (ICD -Y)", "Panneau (ICD -Y)" } },
            { "rq_wing",           new[] { "Wing {0}", "Panneau {0}" } },
            { "deploy_both_wings", new[] { "Both wings", "Les deux panneaux" } },
            { "rq_confirm",  new[] { "Confirm: {0}", "Confirmer : {0}" } },
            { "rq_pick",     new[] { "Pick a request, then confirm it.", "Choisissez une demande, puis confirmez-la." } },
            { "rq_armed",    new[] { "Press Confirm within 10 s to send: {0}", "Appuyez sur Confirmer dans les 10 s pour envoyer : {0}" } },
            { "rq_cancel",   new[] { "Cancel", "Annuler" } },
            { "rq_sent_ok",  new[] { "Request sent; waiting for the flight director.", "Demande envoyée ; en attente du directeur de vol." } },
            { "rq_blocked_warn", new[] { "Not sent: the data warning is showing.", "Non envoyée : l'alerte de données est affichée." } },
            { "rq_unknown",  new[] { "Not sent: unknown request.", "Non envoyée : demande inconnue." } },
            { "rq_not_connected", new[] { "Not sent: the request link is not connected.", "Non envoyée : le lien des demandes n'est pas connecté." } },
            { "rq_too_fast", new[] { "Not sent: wait 2 s between requests.", "Non envoyée : attendez 2 s entre deux demandes." } },
            { "rq_too_many", new[] { "Not sent: 3 requests are already open.", "Non envoyée : 3 demandes sont déjà ouvertes." } },
            { "rq_send_failed", new[] { "Not sent: the link failed.", "Non envoyée : le lien a échoué." } },
            { "rq_none",     new[] { "No requests yet.", "Aucune demande pour l'instant." } },
            { "rq_off",      new[] { "Requests are off. Switch on \"Flight director\" on the Info page when the flight director is there.",
                                     "Demandes désactivées. Activez « Directeur de vol » sur la page Info quand le directeur de vol est présent." } },
            { "rq_fd_note",  new[] { "A flight director answers only during scheduled demos; unanswered requests expire after 15 min.",
                                     "Un directeur de vol ne répond que pendant les démonstrations prévues ; sans réponse, une demande expire après 15 min." } },
            { "rq_age",      new[] { "open {0}:{1:00}, expires in about {2} min", "ouverte {0}:{1:00}, expire dans environ {2} min" } },
            { "rq_withdraw", new[] { "Withdraw last", "Retirer la dernière" } },
            { "rq_withdrawing", new[] { "withdrawing", "retrait demandé" } },
            { "rq_wd_sent",  new[] { "Withdraw sent for {0}.", "Retrait envoyé pour {0}." } },
            { "rq_wd_not_pending", new[] { "No pending request to withdraw.", "Aucune demande en attente à retirer." } },
            { "rq_list",     new[] { "Refresh list", "Actualiser la liste" } },
            { "rq_list_sent", new[] { "Asked the server for the state of our requests.", "État de nos demandes demandé au serveur." } },
            { "rq_sent_note", new[] { "SENT means the command left the ground. Watch the wing and antenna status to see if it deployed.",
                                      "ENVOYÉE signifie que la commande est partie du sol. Regardez l'état des panneaux et de l'antenne pour savoir si le déploiement a eu lieu." } },
        };
    }
}
