// Texts in the same six languages as the other TV Beam apps.

import GLib from 'gi://GLib';

const LANGUAGES = ['en', 'de', 'fr', 'es', 'it', 'nl'];

const TEXTS = {
    //           en, de, fr, es, it, nl
    pickTv: ['Pick a TV', 'TV auswählen', 'Choisir un téléviseur', 'Elegir un televisor', 'Scegli un TV', 'Kies een tv'],
    connecting: ['Connecting…', 'Verbinde…', 'Connexion…', 'Conectando…', 'Connessione…', 'Verbinden…'],
    searching: ['Searching for TVs…', 'Suche nach Fernsehern…', 'Recherche de téléviseurs…', 'Buscando televisores…', 'Ricerca dei TV…', 'Zoeken naar tv’s…'],
    openOnTv: ['Open TV Beam on the TV', 'Öffne TV Beam auf dem Fernseher', 'Ouvrez TV Beam sur le téléviseur', 'Abre TV Beam en el televisor', 'Apri TV Beam sul TV', 'Open TV Beam op de tv'],
    enterAddress: ['Enter IP address…', 'IP Adresse eingeben…', 'Saisir l’adresse IP…', 'Introducir la IP…', 'Inserisci l’indirizzo IP…', 'IP-adres invoeren…'],
    addressTitle: ['Connect to a TV', 'Mit Fernseher verbinden', 'Se connecter à un téléviseur', 'Conectar con un televisor', 'Connetti a un TV', 'Verbinden met een tv'],
    addressHint: [
        'TV Beam on the TV shows its IP address.',
        'TV Beam auf dem Fernseher zeigt die IP Adresse an.',
        'TV Beam affiche l’adresse IP sur le téléviseur.',
        'TV Beam muestra la dirección IP en el televisor.',
        'TV Beam mostra l’indirizzo IP sul TV.',
        'TV Beam op de tv toont het IP-adres.'],
    cancel: ['Cancel', 'Abbrechen', 'Annuler', 'Cancelar', 'Annulla', 'Annuleren'],
    connect: ['Connect', 'Verbinden', 'Connecter', 'Conectar', 'Connetti', 'Verbinden'],
    stop: ['Stop streaming', 'Streaming beenden', 'Arrêter la diffusion', 'Detener transmisión', 'Interrompi trasmissione', 'Streamen stoppen'],
    screen: ['Screen', 'Bildschirm', 'Écran', 'Pantalla', 'Schermo', 'Scherm'],
    screenMain: ['Main screen', 'Hauptbildschirm', 'Écran principal', 'Pantalla principal', 'Schermo principale', 'Hoofdscherm'],
    screenExtra: ['TV as an extra screen', 'Fernseher als Zusatzbildschirm', 'TV comme écran supplémentaire', 'TV como pantalla adicional', 'TV come schermo aggiuntivo', 'Tv als extra scherm'],
    quality: ['Picture quality', 'Bildqualität', 'Qualité d’image', 'Calidad de imagen', 'Qualità dell’immagine', 'Beeldkwaliteit'],
    smooth: ['Smooth (720p)', 'Flüssig (720p)', 'Fluide (720p)', 'Fluida (720p)', 'Fluida (720p)', 'Vloeiend (720p)'],
    balanced: ['Balanced (1080p)', 'Ausgewogen (1080p)', 'Équilibrée (1080p)', 'Equilibrada (1080p)', 'Bilanciata (1080p)', 'Gebalanceerd (1080p)'],
    maximum: ['Maximum (1440p)', 'Maximal (1440p)', 'Maximale (1440p)', 'Máxima (1440p)', 'Massima (1440p)', 'Maximaal (1440p)'],
    sound: ['Sound plays on', 'Ton abspielen auf', 'Son sur', 'Sonido en', 'Audio su', 'Geluid op'],
    soundTv: ['TV', 'Fernseher', 'TV', 'TV', 'TV', 'Tv'],
    soundBoth: ['Both', 'Beide', 'Les deux', 'Ambos', 'Entrambi', 'Beide'],
    soundPc: ['PC', 'PC', 'PC', 'PC', 'PC', 'Pc'],
    unreachable: [
        '%s is not answering. Is TV Beam open on the TV?',
        '%s antwortet nicht. Ist TV Beam auf dem Fernseher geöffnet?',
        '%s ne répond pas. TV Beam est-il ouvert sur le téléviseur ?',
        '%s no responde. ¿Está TV Beam abierto en el televisor?',
        '%s non risponde. TV Beam è aperto sul TV?',
        '%s reageert niet. Is TV Beam geopend op de tv?'],
    incompatible: [
        '%s runs a different TV Beam version. Please update both apps.',
        'Auf %s läuft eine andere Version von TV Beam. Bitte beide Apps aktualisieren.',
        '%s utilise une autre version de TV Beam. Mettez les deux applications à jour.',
        '%s usa otra versión de TV Beam. Actualiza ambas aplicaciones.',
        '%s usa un’altra versione di TV Beam. Aggiorna entrambe le app.',
        '%s gebruikt een andere versie van TV Beam. Werk beide apps bij.'],
    disconnected: [
        'The connection to %s was lost.',
        'Die Verbindung zu %s wurde getrennt.',
        'La connexion à %s a été perdue.',
        'Se perdió la conexión con %s.',
        'La connessione a %s si è interrotta.',
        'De verbinding met %s is verbroken.'],
    capture: [
        'The screen could not be captured.',
        'Der Bildschirm konnte nicht aufgenommen werden.',
        'Impossible de capturer l’écran.',
        'No se pudo capturar la pantalla.',
        'Impossibile acquisire lo schermo.',
        'Het scherm kon niet worden opgenomen.'],
    serviceMissing: [
        'The TV Beam service could not be started.',
        'Der TV Beam Dienst konnte nicht gestartet werden.',
        'Le service TV Beam n’a pas pu démarrer.',
        'No se pudo iniciar el servicio de TV Beam.',
        'Impossibile avviare il servizio TV Beam.',
        'De TV Beam-service kon niet worden gestart.'],
};

const language = Math.max(0, GLib.get_language_names()
    .map(name => LANGUAGES.indexOf(name.slice(0, 2)))
    .find(index => index >= 0) ?? 0);

/**
 * @param {string} key - name of the text
 * @param {string} [value] - replaces %s
 * @returns {string} the text in the language of the system
 */
export function text(key, value = '') {
    return TEXTS[key][language].replace('%s', () => value);
}
