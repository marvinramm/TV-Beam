// SPDX-FileCopyrightText: 2026 Marvin Ramm
// SPDX-License-Identifier: GPL-2.0-or-later

// Texts in the same six languages as the other TV Beam apps, see strings.json.

import GLib from 'gi://GLib';

let texts = {};
let language = 'en';

/**
 * @param {string} directory - folder of the extension
 */
export function loadTexts(directory) {
    const [, content] = GLib.file_get_contents(`${directory}/strings.json`);
    texts = JSON.parse(new TextDecoder().decode(content));
    language = GLib.get_language_names()
        .map(name => name.slice(0, 2))
        .find(name => name in texts.connect) ?? 'en';
}

/**
 * @param {string} key - name of the text
 * @param {string} [value] - replaces %s
 * @returns {string} the text in the language of the system
 */
export function text(key, value = '') {
    return texts[key][language].replace('%s', () => value);
}
