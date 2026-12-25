// SPDX-FileCopyrightText: 2026 Marvin Ramm
// SPDX-License-Identifier: GPL-2.0-or-later

import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import St from 'gi://St';

import * as Dialog from 'resource:///org/gnome/shell/ui/dialog.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as ModalDialog from 'resource:///org/gnome/shell/ui/modalDialog.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';
import * as QuickSettings from 'resource:///org/gnome/shell/ui/quickSettings.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

import {loadTexts, text} from './strings.js';

const SERVICE = 'app.tvbeam.TvBeam';
const SERVICE_PATH = '/app/tvbeam/TvBeam';
const SEARCH_AGAIN_S = 20; // the service stops searching after 30 seconds

const TvBeamProxy = Gio.DBusProxy.makeProxyWrapper(`
<node>
  <interface name="app.tvbeam.TvBeam1">
    <method name="Cast">
      <arg name="name" type="s" direction="in"/>
      <arg name="host" type="s" direction="in"/>
      <arg name="port" type="q" direction="in"/>
    </method>
    <method name="CastLast"/>
    <method name="Stop"/>
    <method name="Search"/>
    <method name="ListScreens">
      <arg name="screens" type="a(ss)" direction="out"/>
    </method>
    <property name="State" type="s" access="read"/>
    <property name="Error" type="s" access="read"/>
    <property name="Target" type="s" access="read"/>
    <property name="TargetHost" type="s" access="read"/>
    <property name="LastTv" type="s" access="read"/>
    <property name="Tvs" type="a(ssq)" access="read"/>
    <property name="Quality" type="s" access="readwrite"/>
    <property name="Sound" type="s" access="readwrite"/>
    <property name="Screen" type="s" access="readwrite"/>
  </interface>
</node>`);

const AddressDialog = GObject.registerClass(
class TvBeamAddressDialog extends ModalDialog.ModalDialog {
    _init(onConnect) {
        super._init();

        const content = new Dialog.MessageDialogContent({
            title: text('addressTitle'),
            description: text('addressHint'),
        });
        const entry = new St.Entry({
            hint_text: '192.168.1.42',
            can_focus: true,
            x_expand: true,
        });
        content.add_child(entry);
        this.contentLayout.add_child(content);

        const connect = () => {
            const address = entry.text.trim();
            if (!address)
                return;
            this.close();
            onConnect(address);
        };
        entry.clutter_text.connect('activate', connect);
        this.setInitialKeyFocus(entry.clutter_text);
        this.setButtons([
            {label: text('cancel'), action: () => this.close(), key: 27 /* Escape */},
            {label: text('connect'), action: connect, default: true},
        ]);
    }
});

/** Submenu with one checked choice. */
class ChoiceMenu {
    constructor(title, onChosen) {
        this.item = new PopupMenu.PopupSubMenuMenuItem(title);
        this._title = title;
        this._onChosen = onChosen;
        // Closes only the submenu, so several settings can be changed in a row.
        this.item.menu.itemActivated = () => this.item.menu.close();
    }

    /**
     * @param {Array<[string, string]>} choices - values and labels
     * @param {string} current - the value to check
     */
    update(choices, current) {
        this.item.menu.removeAll();
        for (const [value, label] of choices) {
            const choice = this.item.menu.addAction(label, () => this._onChosen(value));
            choice.setOrnament(value === current
                ? PopupMenu.Ornament.CHECK : PopupMenu.Ornament.NONE);
        }
        const label = choices.find(([value]) => value === current)?.[1];
        this.item.label.text = label ? `${this._title}: ${label}` : this._title;
    }
}

const TvBeamToggle = GObject.registerClass({
    Properties: {
        'active': GObject.ParamSpec.boolean('active', null, null,
            GObject.ParamFlags.READABLE, false),
    },
}, class TvBeamToggle extends QuickSettings.QuickMenuToggle {
    _init(icon) {
        super._init({title: 'TV Beam', gicon: icon});
        this._icon = icon;
        this._screens = [];
        this._state = 'idle';
        this._searchTimer = 0;

        this._tvSection = new PopupMenu.PopupMenuSection();
        this.menu.addMenuItem(this._tvSection);
        this.menu.addAction(text('enterAddress'), () => this._askForAddress());
        this.menu.addMenuItem(new PopupMenu.PopupSeparatorMenuItem());
        this._screen = new ChoiceMenu(text('screen'), value => (this._proxy.Screen = value));
        this._quality = new ChoiceMenu(text('quality'), value => (this._proxy.Quality = value));
        this._sound = new ChoiceMenu(text('sound'), value => (this._proxy.Sound = value));
        for (const {item} of [this._screen, this._quality, this._sound])
            this.menu.addMenuItem(item);

        this.menu.connect('open-state-changed', (_menu, open) => this._menuToggled(open));
        this.connect('clicked', () => this._clicked());
        this.connect('destroy', () => this._destroyed());

        this._cancellable = new Gio.Cancellable();
        this._proxy = new TvBeamProxy(Gio.DBus.session, SERVICE, SERVICE_PATH, (_proxy, error) => {
            if (error && !this._cancellable.is_cancelled())
                console.warn(`TV Beam: ${error.message}`);
        }, this._cancellable);
        // The service quits when it is idle, then the owner of the name changes.
        this._proxyHandlers = ['g-properties-changed', 'notify::g-name-owner']
            .map(name => this._proxy.connect(name, () => this._sync()));
        this._sync();
    }

    get active() {
        return this._state === 'live' || this._state === 'connecting';
    }

    _clicked() {
        if (this.active)
            this._call('Stop');
        else if (this._lastTv)
            this._cast('CastLast');
        else
            this.menu.open();
    }

    _menuToggled(open) {
        if (this._searchTimer)
            GLib.source_remove(this._searchTimer);
        this._searchTimer = 0;
        if (!open)
            return;
        this._call('Search');
        this._searchTimer = GLib.timeout_add_seconds(GLib.PRIORITY_DEFAULT, SEARCH_AGAIN_S, () => {
            this._call('Search');
            return GLib.SOURCE_CONTINUE;
        });
        this._call('ListScreens').then(result => {
            if (result) {
                [this._screens] = result;
                this._syncSettings();
            }
        });
    }

    _askForAddress() {
        Main.panel.closeQuickSettings();
        new AddressDialog(address => this._cast('Cast', '', address, 0)).open();
    }

    _cast(method, ...args) {
        Main.panel.closeQuickSettings(); // or it would be the first thing on the TV
        this._call(method, ...args);
    }

    /** Returns the result, or null after showing the error. */
    async _call(method, ...args) {
        try {
            return await this._proxy[`${method}Async`](...args);
        } catch (e) {
            if (!this._cancellable.is_cancelled())
                Main.notifyError('TV Beam', `${text('serviceMissing')}\n${e.message}`);
            return null;
        }
    }

    _sync() {
        const running = this._proxy.g_name_owner !== null;
        const before = this._state;
        this._state = running ? this._proxy.State ?? 'idle' : 'idle';
        // Remembered, because the service is not always running.
        this._lastTv = this._proxy.LastTv ?? this._lastTv;
        const target = this._proxy.Target ?? '';

        this.checked = this.active;
        this.subtitle = {live: target, connecting: text('connecting')}[this._state] ??
            (this._lastTv || text('pickTv'));
        this._syncTvs();
        this._syncSettings();
        this.notify('active');

        if (this._state === 'error' && before !== 'error')
            Main.notifyError('TV Beam', text(this._proxy.Error, target));
    }

    _syncTvs() {
        const tvs = [...this._proxy.Tvs ?? []];
        const target = this.active ? this._proxy.TargetHost : null;
        const hint = tvs.length > 0 ? text('pickTv') : text('openOnTv');
        this.menu.setHeader(this._icon, 'TV Beam', this.active ? this.subtitle : hint);
        // The TV in use stays in the list, also when it was entered by hand.
        if (target && !tvs.some(([, host]) => host === target))
            tvs.unshift([this._proxy.Target, target, 0]);

        const shown = JSON.stringify([tvs, target]);
        if (shown === this._shownTvs)
            return; // keeps the keyboard focus while searching
        this._shownTvs = shown;

        this._tvSection.removeAll();
        for (const [name, host, port] of tvs) {
            const inUse = host === target;
            const label = inUse ? `${name} · ${text('stop')}` : name;
            const item = this._tvSection.addAction(label, () => {
                if (inUse)
                    this._call('Stop');
                else
                    this._cast('Cast', name, host, port);
            }, 'video-display-symbolic');
            item.setOrnament(inUse ? PopupMenu.Ornament.CHECK : PopupMenu.Ornament.NONE);
        }
        if (tvs.length === 0) {
            this._tvSection.addMenuItem(
                new PopupMenu.PopupMenuItem(text('searching'), {reactive: false}));
        }
    }

    _syncSettings() {
        const {Screen: screen, Quality: quality, Sound: sound} = this._proxy;
        if (quality === null)
            return; // the service is not running, keep what is shown
        const main = [['', text('screenMain')], ['extra', text('screenExtra')]];
        this._update(this._screen, this._screens.length > 1 ? [...main, ...this._screens] : main, screen);
        this._update(this._quality,
            ['smooth', 'balanced', 'maximum'].map(value => [value, text(value)]), quality);
        this._update(this._sound,
            [['tv', text('soundTv')], ['both', text('soundBoth')], ['pc', text('soundPc')]], sound);
    }

    _update(menu, choices, current) {
        const shown = JSON.stringify([choices, current]);
        if (menu.shown !== shown)
            menu.update(choices, current);
        menu.shown = shown;
    }

    _destroyed() {
        this._cancellable.cancel();
        for (const handler of this._proxyHandlers)
            this._proxy.disconnect(handler);
        if (this._searchTimer)
            GLib.source_remove(this._searchTimer);
        this._searchTimer = 0;
    }
});

export default class TvBeamExtension extends Extension {
    enable() {
        loadTexts(this.path);
        const icon = Gio.icon_new_for_string(`${this.path}/icons/tv-beam-symbolic.svg`);
        const toggle = new TvBeamToggle(icon);
        this._indicator = new QuickSettings.SystemIndicator();
        const panelIcon = this._indicator._addIndicator();
        panelIcon.gicon = icon;
        toggle.bind_property('active', panelIcon, 'visible', GObject.BindingFlags.SYNC_CREATE);
        this._indicator.quickSettingsItems.push(toggle);
        Main.panel.statusArea.quickSettings.addExternalIndicator(this._indicator);
    }

    disable() {
        this._indicator.quickSettingsItems.forEach(item => item.destroy());
        this._indicator.destroy();
        this._indicator = null;
    }
}
