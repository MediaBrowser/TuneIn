'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

let localization;
const source = fs.readFileSync(path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn',
    'Configuration', 'localization.js'), 'utf8');
vm.runInNewContext(source, { define: (_dependencies, factory) => { localization = factory(); } });

test('locale selection falls back through regions and scripts to English', () => {
    const available = ['en', 'de', 'zh-Hant'];
    assert.equal(localization.resolveLocale('de-CH', available), 'de');
    assert.equal(localization.resolveLocale('zh-Hant-TW', available), 'zh-Hant');
    assert.equal(localization.resolveLocale('zh-Hant-TW', ['en', 'zh']), 'en');
    assert.equal(localization.resolveLocale('zh-Hans-CN', ['en', 'zh-Hant', 'zh']), 'en');
    assert.equal(localization.resolveLocale('ja-JP', available), 'en');
    assert.equal(localization.resolveLocale('../de', available), 'en');
});

test('notice translations cover the tested Emby display language options', () => {
    const locales = ['sq', 'ar', 'bg', 'ca', 'zh-CN', 'zh-TW', 'zh-HK', 'hr', 'cs', 'da', 'nl',
        'et', 'fi', 'fr', 'fr-CA', 'de', 'el', 'he', 'hi-IN', 'hu', 'id', 'it', 'ja', 'kk',
        'ko', 'lt', 'ms', 'nb', 'no', 'fa', 'pl', 'pt-BR', 'pt-PT', 'ro', 'ru', 'sk', 'sl',
        'es', 'es-419', 'es-AR', 'es-MX', 'es-US', 'sv', 'gsw', 'th', 'tr', 'uk', 'vi'];
    for (const locale of locales) {
        const notice = localization.missingTranslationNotice(locale, 'English fallback');
        assert.notEqual(notice, 'English fallback', locale);
        assert.ok(notice.length > 0 && !notice.includes('\uFFFD'), locale);
    }
    assert.match(localization.missingTranslationNotice('fr-CA', ''), /anglais/);
    assert.match(localization.missingTranslationNotice('zh-Hant-TW', ''), /英文/);
    assert.match(localization.missingTranslationNotice('zh-Hans-CN', ''), /英语/);
    assert.equal(localization.missingTranslationNotice('zh-Hani-CN', 'English fallback'), 'English fallback');
    assert.equal(localization.missingTranslationNotice('xx', 'English fallback'), 'English fallback');
    assert.equal(localization.missingTranslationNotice('../fr', 'English fallback'), 'English fallback');
});

test('catalog rejects unknown keys and missing, extra or repeated placeholders', () => {
    const english = { greeting: 'Hello {name}', count: '{count} of {total}' };
    assert.doesNotThrow(() => localization.validateCatalog(english, { greeting: 'Hallo {name}' }));
    assert.throws(() => localization.validateCatalog(english, { unknown: 'Hallo' }), /Unknown/);
    for (const value of ['Hallo', 'Hallo {name} {other}', 'Hallo {name} {name}']) {
        assert.throws(() => localization.validateCatalog(english, { greeting: value }), /placeholders/);
    }
});

test('missing translations fall back to English and interpolate as text', () => {
    const english = { greeting: 'Hello {name}', other: 'Saved' };
    const translated = { greeting: 'Hallo {name}' };
    localization.validateCatalog(english, translated);
    assert.equal(localization.translate(english, translated, 'greeting', { name: '<test>' }), 'Hallo <test>');
    assert.equal(localization.translate(english, translated, 'other'), 'Saved');
    assert.throws(() => localization.translate(english, translated, 'missing'), /Unknown/);
});

test('independent user contexts apply their own plural forms and fallback', () => {
    const english = { 'pages.one': '{count} page', 'pages.other': '{count} pages', saved: 'Saved' };
    const german = { 'pages.one': '{count} Seite', 'pages.other': '{count} Seiten', saved: 'Gespeichert' };
    const japanese = { 'pages.other': '{count}ページ' };
    const de = localization.createContext(english, german, 'de-DE');
    const ja = localization.createContext(english, japanese, 'ja-JP');
    assert.equal(de.plural('pages', 1, { count: 1 }), '1 Seite');
    assert.equal(de.plural('pages', 2, { count: 2 }), '2 Seiten');
    assert.equal(ja.plural('pages', 1, { count: 1 }), '1ページ');
    assert.equal(ja.text('saved'), 'Saved');
    assert.equal(de.text('saved'), 'Gespeichert');
});

test('additional plural forms use English other as the placeholder reference', () => {
    const english = { 'pages.one': '{count} page', 'pages.other': '{count} pages' };
    const polish = { 'pages.few': '{count} strony', 'pages.many': '{count} stron' };
    const context = localization.createContext(english, polish, 'pl');
    assert.equal(context.plural('pages', 2, { count: 2 }), '2 strony');
    assert.equal(context.plural('pages', 5, { count: 5 }), '5 stron');
    assert.throws(() => localization.validateCatalog(english, { 'pages.few': 'strony' }), /placeholders/);
    assert.throws(() => localization.validateCatalog(english, { 'other.few': '{count}' }), /Unknown/);
});

test('static text localization preserves markup, whitespace and later dynamic updates', () => {
    const english = { title: 'Settings', help: 'Help' };
    const german = { title: '<Einstellungen>', help: 'Hilfe' };
    const text = { nodeType: 3, nodeValue: '  Settings\n' };
    const nested = { nodeType: 1 };
    const element = {
        childNodes: [text, nested],
        attributes: { 'aria-label': 'Help', 'data-tunein-l10n': JSON.stringify([
            ['text', 0, 'title'], ['attr', 'aria-label', 'help']
        ]) },
        getAttribute(name) { return this.attributes[name]; },
        setAttribute(name, value) { this.attributes[name] = value; }
    };
    const root = { querySelectorAll: () => [element] };
    const de = localization.createContext(english, german, 'de');
    const en = localization.createContext(english, {}, 'en');
    assert.deepEqual(Array.from(de.renderStatic(root)), []);
    assert.equal(text.nodeValue, '  <Einstellungen>\n');
    assert.equal(element.attributes['aria-label'], 'Hilfe');
    assert.equal(element.childNodes[1], nested);
    text.nodeValue = 'Provider text';
    assert.deepEqual(Array.from(en.renderStatic(root)), ['title']);
    assert.equal(text.nodeValue, 'Provider text');
    assert.equal(element.attributes['aria-label'], 'Help');
});

test('plural selection falls back when Intl.PluralRules is unavailable', () => {
    let legacy;
    vm.runInNewContext(source, {
        Intl: { NumberFormat: Intl.NumberFormat, DateTimeFormat: Intl.DateTimeFormat },
        define: (_dependencies, factory) => { legacy = factory(); }
    });
    const context = legacy.createContext({ 'item.one': 'one', 'item.other': 'many' }, {}, 'en');
    assert.equal(context.plural('item', 1), 'one');
    assert.equal(context.plural('item', 2), 'many');
});

test('bundled translations match current English message placeholders', () => {
    const catalogDir = path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn', 'Localization');
    const english = JSON.parse(fs.readFileSync(path.join(catalogDir, 'en.json'), 'utf8'));
    assert.equal(english.locale, 'en');
    assert.equal(english.schemaVersion, 1);
    for (const locale of ['de', 'ja']) {
        const catalog = JSON.parse(fs.readFileSync(path.join(catalogDir, locale + '.json'), 'utf8'));
        assert.equal(catalog.locale, locale);
        assert.equal(catalog.schemaVersion, 1);
        assert.ok(Object.values(catalog.strings).every(value => !value.includes('\uFFFD')));
        assert.doesNotThrow(() => localization.validateCatalog(english.strings, catalog.strings));
        assert.deepEqual(Object.keys(catalog.strings).sort(), Object.keys(english.strings).sort());
    }
    const japanese = JSON.parse(fs.readFileSync(path.join(catalogDir, 'ja.json'), 'utf8'));
    assert.equal(japanese.strings['localization.refreshTitle'], '\u7ffb\u8a33\u306e\u66f4\u65b0');
});

test('English dynamic catalog matches the dashboard message tables', () => {
    const configDir = path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn', 'Configuration');
    const catalogDir = path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn', 'Localization');
    const english = JSON.parse(fs.readFileSync(path.join(catalogDir, 'en.json'), 'utf8'));
    const dashboard = fs.readFileSync(path.join(configDir, 'configPage.js'), 'utf8');
    const marker = '    var messagePluralRules =';
    assert.ok(dashboard.includes(marker));
    let tables;
    vm.runInNewContext(dashboard.replace(marker,
        '    return { messages, stateLabels, categoryLabels, activityLabels, displayTextKeys };\n' + marker), {
        define: (_dependencies, factory) => { tables = factory(); }
    });
    const actual = {};
    function flatten(prefix, object) {
        for (const [key, value] of Object.entries(object)) {
            const name = prefix + '.' + key;
            if (typeof value === 'string') actual[name] = value;
            else flatten(name, value);
        }
    }
    for (const name of ['messages', 'stateLabels', 'categoryLabels', 'activityLabels'])
        flatten(name, tables[name]);
    const dynamic = Object.fromEntries(Object.entries(english.strings).filter(([key]) => /^(messages|stateLabels|categoryLabels|activityLabels)\./.test(key)));
    assert.deepEqual(actual, dynamic);
    for (const [label, key] of Object.entries(tables.displayTextKeys)) {
        assert.equal(english.strings[key], label);
    }
});

test('literal dashboard localization keys exist in the English catalog', () => {
    const root = path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn');
    const english = JSON.parse(fs.readFileSync(path.join(root, 'Localization', 'en.json'), 'utf8')).strings;
    const dashboard = fs.readFileSync(path.join(root, 'Configuration', 'configPage.js'), 'utf8');
    for (const match of dashboard.matchAll(/["'](inline\.[^"']+)["']/g))
        assert.ok(Object.hasOwn(english, match[1]), `Unknown localization key: ${match[1]}`);
});

test('annotated static dashboard text uses existing English resource keys', () => {
    const root = path.join(__dirname, '..', 'MediaBrowser.Plugins.TuneIn');
    const english = JSON.parse(fs.readFileSync(path.join(root, 'Localization', 'en.json'), 'utf8'));
    const html = fs.readFileSync(path.join(root, 'Configuration', 'configPage.html'), 'utf8');
    const keys = new Set();
    for (const match of html.matchAll(/data-tunein-l10n="([^"]*)"/g)) {
        const descriptors = JSON.parse(match[1].replace(/&quot;/g, '"').replace(/&amp;/g, '&'));
        for (const [kind, slot, key] of descriptors) {
            assert.ok(kind === 'text' || kind === 'attr');
            assert.ok((kind === 'text' && Number.isInteger(slot)) || (kind === 'attr' && typeof slot === 'string'));
            assert.ok(Object.hasOwn(english.strings, key), key);
            if (key.startsWith('ui.')) keys.add(key);
        }
    }
    assert.deepEqual([...keys].sort(), Object.keys(english.strings).filter(key => key.startsWith('ui.')).sort());
});
