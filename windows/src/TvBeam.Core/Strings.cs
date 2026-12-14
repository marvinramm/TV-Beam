using System.Globalization;

namespace TvBeam.Core;

/// <summary>UI texts of the Windows app in the same six languages as the Android apps.</summary>
public static class Strings
{
    public static readonly string[] Languages = ["en", "de", "fr", "es", "it", "nl"];

    private static readonly Dictionary<string, string[]> Table = new()
    {
        //                         en, de, fr, es, it, nl
        ["Tagline"] = [
            "Mirror your PC to Google TV – right in your home network",
            "Spiegle deinen PC auf Google TV – direkt im Heimnetz",
            "Diffusez l’écran de votre PC sur Google TV – en réseau local",
            "Duplica tu PC en Google TV – directamente en tu red local",
            "Duplica il PC su Google TV – direttamente nella rete di casa",
            "Spiegel je pc naar Google TV – gewoon in je thuisnetwerk"],
        ["SectionTvs"] = ["TVs in your network", "Fernseher im Netzwerk", "Téléviseurs du réseau", "Televisores en tu red", "TV nella rete", "Tv’s in je netwerk"],
        ["Searching"] = ["Searching for TVs…", "Suche nach Fernsehern…", "Recherche de téléviseurs…", "Buscando televisores…", "Ricerca dei TV…", "Zoeken naar tv’s…"],
        ["SearchingHint"] = [
            "Open TV Beam on your Google TV. PC and TV must be on the same network.",
            "Öffne TV Beam auf deinem Google TV. PC und Fernseher müssen im selben Netzwerk sein.",
            "Ouvrez TV Beam sur votre Google TV. Le PC et le téléviseur doivent être sur le même réseau.",
            "Abre TV Beam en tu Google TV. El PC y el televisor deben estar en la misma red.",
            "Apri TV Beam sulla tua Google TV. PC e TV devono essere nella stessa rete.",
            "Open TV Beam op je Google TV. Pc en tv moeten in hetzelfde netwerk zitten."],
        ["Cast"] = ["Cast", "Streamen", "Diffuser", "Transmitir", "Trasmetti", "Casten"],
        ["ManualTitle"] = ["Not listed? Enter the TV’s IP address", "Nicht dabei? IP-Adresse des Fernsehers eingeben", "Absent ? Saisissez l’adresse IP du téléviseur", "¿No aparece? Introduce la IP del televisor", "Non c’è? Inserisci l’indirizzo IP del TV", "Staat hij er niet bij? Voer het IP-adres van de tv in"],
        ["ManualHint"] = ["e.g. 192.168.1.42", "z. B. 192.168.1.42", "ex. 192.168.1.42", "p. ej. 192.168.1.42", "es. 192.168.1.42", "bijv. 192.168.1.42"],
        ["ManualGo"] = ["Connect", "Verbinden", "Connecter", "Conectar", "Connetti", "Verbinden"],
        ["SectionSettings"] = ["Settings", "Einstellungen", "Réglages", "Ajustes", "Impostazioni", "Instellingen"],
        ["Screen"] = ["Screen", "Bildschirm", "Écran", "Pantalla", "Schermo", "Scherm"],
        ["ScreenItem"] = ["Screen {0} · {1} × {2}", "Bildschirm {0} · {1} × {2}", "Écran {0} · {1} × {2}", "Pantalla {0} · {1} × {2}", "Schermo {0} · {1} × {2}", "Scherm {0} · {1} × {2}"],
        ["ScreenPrimary"] = ["main screen", "Hauptbildschirm", "écran principal", "pantalla principal", "schermo principale", "hoofdscherm"],
        ["ScreenExtend"] = [
            "TV as an extra screen (extends the desktop)",
            "Fernseher als zusätzlicher Bildschirm (Desktop erweitern)",
            "TV comme écran supplémentaire (étend le bureau)",
            "TV como pantalla adicional (extiende el escritorio)",
            "TV come schermo aggiuntivo (estende il desktop)",
            "Tv als extra scherm (bureaublad uitbreiden)"],
        ["ExtendHint"] = [
            "While casting, the TV behaves like a second monitor: drag windows onto it, the mouse moves across. It disappears again when you stop.",
            "Beim Übertragen verhält sich der Fernseher wie ein zweiter Monitor: Fenster hinüberziehen, die Maus wandert mit. Beim Beenden verschwindet er wieder.",
            "Pendant la diffusion, la TV se comporte comme un second écran : faites-y glisser des fenêtres, la souris passe d’un écran à l’autre. Il disparaît à l’arrêt.",
            "Durante la transmisión, la TV se comporta como un segundo monitor: arrastra ventanas a ella y el ratón pasa de una a otra. Desaparece al detener.",
            "Durante la trasmissione la TV si comporta come un secondo monitor: trascina le finestre, il mouse passa da uno all’altro. Sparisce quando interrompi.",
            "Tijdens het casten gedraagt de tv zich als een tweede monitor: sleep vensters erheen, de muis beweegt mee. Hij verdwijnt weer als je stopt."],
        ["ExtendDriverNeeded"] = [
            "This needs the free Parsec Virtual Display Driver (signed, by Parsec) once. TV Beam downloads it from Parsec and installs it; Windows asks for permission.",
            "Dafür braucht TV Beam einmalig den kostenlosen Parsec Virtual Display Driver (signiert, von Parsec). TV Beam lädt ihn bei Parsec herunter und installiert ihn; Windows fragt dabei nach der Berechtigung.",
            "Il faut une seule fois le pilote gratuit Parsec Virtual Display Driver (signé, par Parsec). TV Beam le télécharge chez Parsec et l’installe ; Windows demande l’autorisation.",
            "Hace falta una vez el controlador gratuito Parsec Virtual Display Driver (firmado, de Parsec). TV Beam lo descarga de Parsec y lo instala; Windows pedirá permiso.",
            "Serve una sola volta il driver gratuito Parsec Virtual Display Driver (firmato, di Parsec). TV Beam lo scarica da Parsec e lo installa; Windows chiederà l’autorizzazione.",
            "Hiervoor is eenmalig de gratis Parsec Virtual Display Driver nodig (ondertekend, van Parsec). TV Beam downloadt hem bij Parsec en installeert hem; Windows vraagt om toestemming."],
        ["ExtendInstall"] = ["Install driver", "Treiber installieren", "Installer le pilote", "Instalar controlador", "Installa driver", "Driver installeren"],
        ["ExtendDownloading"] = ["Downloading the driver…", "Treiber wird heruntergeladen…", "Téléchargement du pilote…", "Descargando el controlador…", "Download del driver…", "Driver wordt gedownload…"],
        ["ExtendInstalling"] = ["Installing the driver…", "Treiber wird installiert…", "Installation du pilote…", "Instalando el controlador…", "Installazione del driver…", "Driver wordt geïnstalleerd…"],
        ["ExtendInstalled"] = ["Driver installed. Ready.", "Treiber installiert. Bereit.", "Pilote installé. Prêt.", "Controlador instalado. Listo.", "Driver installato. Pronto.", "Driver geïnstalleerd. Klaar."],
        ["ExtendCancelled"] = ["Installation cancelled.", "Installation abgebrochen.", "Installation annulée.", "Instalación cancelada.", "Installazione annullata.", "Installatie geannuleerd."],
        ["ExtendRestart"] = [
            "Restart Windows to finish installing the driver.",
            "Starte Windows neu, um die Treiberinstallation abzuschließen.",
            "Redémarrez Windows pour terminer l’installation du pilote.",
            "Reinicia Windows para terminar de instalar el controlador.",
            "Riavvia Windows per completare l’installazione del driver.",
            "Start Windows opnieuw op om de installatie van de driver af te ronden."],
        ["ExtendInstallFailed"] = [
            "The driver could not be installed: {0}",
            "Der Treiber konnte nicht installiert werden: {0}",
            "Le pilote n’a pas pu être installé : {0}",
            "No se pudo instalar el controlador: {0}",
            "Impossibile installare il driver: {0}",
            "De driver kon niet worden geïnstalleerd: {0}"],
        ["ExtendNoDriver"] = [
            "The virtual display driver is not installed.",
            "Der Treiber für den virtuellen Bildschirm ist nicht installiert.",
            "Le pilote d’écran virtuel n’est pas installé.",
            "El controlador de pantalla virtual no está instalado.",
            "Il driver dello schermo virtuale non è installato.",
            "De driver voor het virtuele scherm is niet geïnstalleerd."],
        ["ExtendFailed"] = [
            "Windows did not add the extra screen.",
            "Windows hat den zusätzlichen Bildschirm nicht hinzugefügt.",
            "Windows n’a pas ajouté l’écran supplémentaire.",
            "Windows no añadió la pantalla adicional.",
            "Windows non ha aggiunto lo schermo aggiuntivo.",
            "Windows heeft het extra scherm niet toegevoegd."],
        ["Quality"] = ["Picture quality", "Bildqualität", "Qualité d’image", "Calidad de imagen", "Qualità dell’immagine", "Beeldkwaliteit"],
        ["QualitySmooth"] = ["Smooth", "Flüssig", "Fluide", "Fluida", "Fluida", "Vloeiend"],
        ["QualityBalanced"] = ["Balanced", "Ausgewogen", "Équilibrée", "Equilibrada", "Bilanciata", "Gebalanceerd"],
        ["QualitySharp"] = ["Maximum", "Maximal", "Maximale", "Máxima", "Massima", "Maximaal"],
        ["QualitySmoothDesc"] = [
            "720p, low bandwidth – best for weak Wi-Fi",
            "720p, wenig Bandbreite – ideal bei schwachem WLAN",
            "720p, peu de bande passante – idéal en Wi-Fi faible",
            "720p, poco ancho de banda – ideal con Wi-Fi débil",
            "720p, poca banda – ideale con Wi-Fi debole",
            "720p, weinig bandbreedte – ideaal bij zwakke wifi"],
        ["QualityBalancedDesc"] = [
            "1080p – the best choice for most networks",
            "1080p – die beste Wahl für die meisten Netzwerke",
            "1080p – le meilleur choix pour la plupart des réseaux",
            "1080p – la mejor opción para la mayoría de redes",
            "1080p – la scelta migliore per la maggior parte delle reti",
            "1080p – de beste keuze voor de meeste netwerken"],
        ["QualitySharpDesc"] = [
            "Up to 1440p, high bit rate – for fast Wi-Fi or LAN",
            "Bis 1440p, hohe Bitrate – für schnelles WLAN oder LAN",
            "Jusqu’à 1440p, débit élevé – pour Wi-Fi rapide ou Ethernet",
            "Hasta 1440p, alta tasa de bits – para Wi-Fi rápido o cable",
            "Fino a 1440p, bitrate alto – per Wi-Fi veloce o cavo",
            "Tot 1440p, hoge bitrate – voor snelle wifi of kabel"],
        ["AudioTitle"] = ["Sound plays on", "Ton abspielen auf", "Son sur", "Sonido en", "Audio su", "Geluid op"],
        ["AudioTv"] = ["TV", "Fernseher", "TV", "TV", "TV", "Tv"],
        ["AudioBoth"] = ["Both", "Beide", "Les deux", "Ambos", "Entrambi", "Beide"],
        ["AudioPc"] = ["PC", "PC", "PC", "PC", "PC", "Pc"],
        ["AudioTvDesc"] = [
            "Only the TV plays the sound, the PC speakers are muted while casting",
            "Nur der Fernseher spielt den Ton, die PC-Lautsprecher sind beim Übertragen stumm",
            "Seule la TV diffuse le son, les haut-parleurs du PC sont coupés pendant la diffusion",
            "Solo la TV reproduce el sonido, los altavoces del PC se silencian durante la transmisión",
            "Solo la TV riproduce l’audio, gli altoparlanti del PC sono muti durante la trasmissione",
            "Alleen de tv speelt het geluid af, de pc-speakers zijn stil tijdens het casten"],
        ["AudioBothDesc"] = [
            "Sound on the TV and on the PC",
            "Ton auf dem Fernseher und am PC",
            "Son sur la TV et sur le PC",
            "Sonido en la TV y en el PC",
            "Audio sulla TV e sul PC",
            "Geluid op de tv en op de pc"],
        ["AudioPcDesc"] = [
            "The sound stays on the PC, only the picture goes to the TV",
            "Der Ton bleibt am PC, nur das Bild geht an den Fernseher",
            "Le son reste sur le PC, seule l’image va à la TV",
            "El sonido se queda en el PC, solo la imagen va a la TV",
            "L’audio resta sul PC, alla TV va solo l’immagine",
            "Het geluid blijft op de pc, alleen het beeld gaat naar de tv"],
        ["DrmHint"] = [
            "Copy-protected video (e.g. Netflix in the browser) may stay black.",
            "Kopiergeschützte Videos (z. B. Netflix im Browser) bleiben eventuell schwarz.",
            "Les vidéos protégées (ex. Netflix dans le navigateur) peuvent rester noires.",
            "Los vídeos protegidos (p. ej. Netflix en el navegador) pueden verse en negro.",
            "I video protetti (es. Netflix nel browser) potrebbero restare neri.",
            "Beveiligde video’s (bijv. Netflix in de browser) kunnen zwart blijven."],
        ["Preparing"] = ["Checking the video encoder…", "Videoencoder wird geprüft…", "Vérification de l’encodeur vidéo…", "Comprobando el codificador de vídeo…", "Verifica del codificatore video…", "Video-encoder wordt gecontroleerd…"],
        ["ConnectingTo"] = ["Connecting to {0}…", "Verbinde mit {0}…", "Connexion à {0}…", "Conectando con {0}…", "Connessione a {0}…", "Verbinden met {0}…"],
        ["Live"] = ["Live on {0}", "Live auf {0}", "En direct sur {0}", "En directo en {0}", "In diretta su {0}", "Live op {0}"],
        ["Stop"] = ["Stop streaming", "Streaming beenden", "Arrêter la diffusion", "Detener transmisión", "Interrompi trasmissione", "Streamen stoppen"],
        ["Version"] = ["Version {0}", "Version {0}", "Version {0}", "Versión {0}", "Versione {0}", "Versie {0}"],
        ["Licenses"] = ["Licenses", "Lizenzen", "Licences", "Licencias", "Licenze", "Licenties"],
        ["Dismiss"] = ["OK", "OK", "OK", "OK", "OK", "OK"],
        ["ErrorUnreachable"] = [
            "{0} is not answering. Is TV Beam open on the TV?",
            "{0} antwortet nicht. Ist TV Beam auf dem Fernseher geöffnet?",
            "{0} ne répond pas. TV Beam est-il ouvert sur le téléviseur ?",
            "{0} no responde. ¿Está TV Beam abierto en el televisor?",
            "{0} non risponde. TV Beam è aperto sul TV?",
            "{0} reageert niet. Is TV Beam geopend op de tv?"],
        ["ErrorIncompatible"] = [
            "This TV runs a different TV Beam version. Please update both apps.",
            "Auf dem Fernseher läuft eine andere TV-Beam-Version. Bitte beide Apps aktualisieren.",
            "Le téléviseur utilise une autre version de TV Beam. Mettez les deux applications à jour.",
            "El televisor usa otra versión de TV Beam. Actualiza ambas aplicaciones.",
            "Il TV usa un’altra versione di TV Beam. Aggiorna entrambe le app.",
            "De tv gebruikt een andere versie van TV Beam. Werk beide apps bij."],
        ["ErrorDisconnected"] = [
            "The connection to {0} was lost.",
            "Die Verbindung zu {0} wurde getrennt.",
            "La connexion à {0} a été perdue.",
            "Se perdió la conexión con {0}.",
            "La connessione a {0} si è interrotta.",
            "De verbinding met {0} is verbroken."],
        ["ErrorFfmpegMissing"] = [
            "ffmpeg.exe is missing. Please extract the complete TV Beam download again.",
            "ffmpeg.exe fehlt. Bitte den kompletten TV-Beam-Download erneut entpacken.",
            "ffmpeg.exe est introuvable. Extrayez à nouveau tout le téléchargement de TV Beam.",
            "Falta ffmpeg.exe. Vuelve a extraer la descarga completa de TV Beam.",
            "ffmpeg.exe non trovato. Estrai di nuovo l’intero download di TV Beam.",
            "ffmpeg.exe ontbreekt. Pak de volledige download van TV Beam opnieuw uit."],
        ["ErrorNoEncoder"] = [
            "No H.264 video encoder works on this PC. Update the graphics driver or install the Media Feature Pack.",
            "Auf diesem PC funktioniert kein H.264-Videoencoder. Bitte Grafiktreiber aktualisieren oder das Media Feature Pack installieren.",
            "Aucun encodeur vidéo H.264 ne fonctionne sur ce PC. Mettez à jour le pilote graphique ou installez le Media Feature Pack.",
            "Ningún codificador H.264 funciona en este PC. Actualiza el controlador gráfico o instala el Media Feature Pack.",
            "Nessun codificatore H.264 funziona su questo PC. Aggiorna il driver grafico o installa il Media Feature Pack.",
            "Geen enkele H.264-encoder werkt op deze pc. Werk het grafische stuurprogramma bij of installeer het Media Feature Pack."],
        ["ErrorCapture"] = [
            "The screen could not be captured.",
            "Der Bildschirm konnte nicht aufgenommen werden.",
            "Impossible de capturer l’écran.",
            "No se pudo capturar la pantalla.",
            "Impossibile acquisire lo schermo.",
            "Het scherm kon niet worden opgenomen."],
        ["ErrorGeneric"] = ["Something went wrong.", "Etwas ist schiefgelaufen.", "Une erreur s’est produite.", "Algo salió mal.", "Qualcosa è andato storto.", "Er ging iets mis."],
        ["ErrorBadAddress"] = [
            "Please enter an IP address like 192.168.1.42.",
            "Bitte eine IP-Adresse wie 192.168.1.42 eingeben.",
            "Saisissez une adresse IP comme 192.168.1.42.",
            "Introduce una dirección IP como 192.168.1.42.",
            "Inserisci un indirizzo IP come 192.168.1.42.",
            "Voer een IP-adres in zoals 192.168.1.42."],
    };

    private static int _index = IndexOf(CultureInfo.CurrentUICulture);

    public static string Language => Languages[_index];

    public static void SetLanguage(CultureInfo culture) => _index = IndexOf(culture);

    private static int IndexOf(CultureInfo culture)
    {
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            var i = Array.IndexOf(Languages, c.TwoLetterISOLanguageName);
            if (i >= 0) return i;
        }
        return 0;
    }

    public static string Get(string key) => Table[key][_index];

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public static IEnumerable<string> Keys => Table.Keys;

    public static string Get(string key, string language) => Table[key][Array.IndexOf(Languages, language)];
}
