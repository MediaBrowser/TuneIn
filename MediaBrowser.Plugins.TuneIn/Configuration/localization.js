define([], function () {
    'use strict';

    var renderedSlots = new WeakMap();
    var missingTranslationNotices = {
        ar: 'لغة عرض Emby التي اخترتها غير متوفرة في TuneIn. تظهر لوحة التحكم باللغة الإنجليزية.',
        bg: 'Избраният език на Emby не е наличен в TuneIn. Контролният панел се показва на английски.',
        ca: "L'idioma de visualització d'Emby seleccionat no està disponible a TuneIn. El tauler de control es mostra en anglès.",
        cs: 'Vybraný jazyk rozhraní Emby není v TuneIn dostupný. Ovládací panel se zobrazuje anglicky.',
        da: 'Det valgte visningssprog i Emby er ikke tilgængeligt i TuneIn. Kontrolpanelet vises på engelsk.',
        de: 'Die gewählte Emby-Anzeigesprache ist in TuneIn nicht verfügbar. Das Bedienfeld wird auf Englisch angezeigt.',
        el: 'Η επιλεγμένη γλώσσα εμφάνισης του Emby δεν είναι διαθέσιμη στο TuneIn. Ο πίνακας ελέγχου εμφανίζεται στα αγγλικά.',
        es: 'El idioma de visualización de Emby seleccionado no está disponible en TuneIn. El panel de control se muestra en inglés.',
        et: 'Valitud Emby kuvakeel pole TuneInis saadaval. Juhtpaneel kuvatakse inglise keeles.',
        fa: 'زبان نمایشی انتخاب‌شدهٔ Emby در TuneIn موجود نیست. پنل کنترل به زبان انگلیسی نمایش داده می‌شود.',
        fi: 'Valitsemasi Embyn näyttökieli ei ole käytettävissä TuneInissa. Ohjauspaneeli näytetään englanniksi.',
        fr: "La langue d'affichage Emby sélectionnée n'est pas disponible dans TuneIn. Le panneau de contrôle est affiché en anglais.",
        gsw: 'D gwählti Emby-Aazeigesproch isch i TuneIn nöd verfüegbar. S Kontrollpänäl wird uf Änglisch aazeigt.',
        he: 'שפת התצוגה שנבחרה ב-Emby אינה זמינה ב-TuneIn. לוח הבקרה מוצג באנגלית.',
        hi: 'चुनी गई Emby प्रदर्शन भाषा TuneIn में उपलब्ध नहीं है। नियंत्रण पैनल अंग्रेज़ी में दिखाया गया है।',
        hr: 'Odabrani jezik prikaza Embyja nije dostupan u TuneInu. Upravljačka ploča prikazuje se na engleskom.',
        hu: 'A kiválasztott Emby-megjelenítési nyelv nem érhető el a TuneInban. A vezérlőpult angolul jelenik meg.',
        id: 'Bahasa tampilan Emby yang dipilih tidak tersedia di TuneIn. Panel kontrol ditampilkan dalam bahasa Inggris.',
        it: 'La lingua di visualizzazione di Emby selezionata non è disponibile in TuneIn. Il pannello di controllo è visualizzato in inglese.',
        ja: '選択したEmbyの表示言語はTuneInでは利用できません。コントロールパネルは英語で表示されます。',
        kk: 'Таңдалған Emby интерфейсінің тілі TuneIn жүйесінде қолжетімді емес. Басқару тақтасы ағылшын тілінде көрсетіледі.',
        ko: '선택한 Emby 표시 언어를 TuneIn에서 사용할 수 없습니다. 제어판이 영어로 표시됩니다.',
        lt: 'Pasirinkta „Emby“ rodymo kalba „TuneIn“ neprieinama. Valdymo skydelis rodomas anglų kalba.',
        ms: 'Bahasa paparan Emby yang dipilih tidak tersedia dalam TuneIn. Panel kawalan dipaparkan dalam bahasa Inggeris.',
        nb: 'Det valgte visningsspråket i Emby er ikke tilgjengelig i TuneIn. Kontrollpanelet vises på engelsk.',
        nl: 'De gekozen weergavetaal van Emby is niet beschikbaar in TuneIn. Het bedieningspaneel wordt in het Engels weergegeven.',
        no: 'Det valgte visningsspråket i Emby er ikke tilgjengelig i TuneIn. Kontrollpanelet vises på engelsk.',
        pl: 'Wybrany język wyświetlania Emby nie jest dostępny w TuneIn. Panel sterowania jest wyświetlany po angielsku.',
        pt: 'O idioma de apresentação do Emby selecionado não está disponível no TuneIn. O painel de controlo é apresentado em inglês.',
        'pt-br': 'O idioma de exibição do Emby selecionado não está disponível no TuneIn. O painel de controle é exibido em inglês.',
        ro: 'Limba de afișare Emby selectată nu este disponibilă în TuneIn. Panoul de control este afișat în engleză.',
        ru: 'Выбранный язык интерфейса Emby недоступен в TuneIn. Панель управления отображается на английском языке.',
        sk: 'Vybraný jazyk rozhrania Emby nie je v TuneIn dostupný. Ovládací panel sa zobrazuje v angličtine.',
        sl: 'Izbrani jezik prikaza Emby ni na voljo v TuneIn. Nadzorna plošča je prikazana v angleščini.',
        sq: 'Gjuha e zgjedhur e shfaqjes së Emby nuk disponohet në TuneIn. Paneli i kontrollit shfaqet në anglisht.',
        sv: 'Det valda visningsspråket i Emby är inte tillgängligt i TuneIn. Kontrollpanelen visas på engelska.',
        th: 'ภาษาที่เลือกสำหรับการแสดงผล Emby ไม่พร้อมใช้งานใน TuneIn แผงควบคุมจะแสดงเป็นภาษาอังกฤษ',
        tr: 'Seçilen Emby görüntüleme dili TuneIn içinde kullanılamıyor. Kontrol paneli İngilizce gösteriliyor.',
        uk: 'Вибрана мова інтерфейсу Emby недоступна в TuneIn. Панель керування відображається англійською.',
        vi: 'Ngôn ngữ hiển thị Emby đã chọn không có trong TuneIn. Bảng điều khiển được hiển thị bằng tiếng Anh.',
        'zh-cn': 'TuneIn 不支持所选的 Emby 显示语言。控制面板以英语显示。',
        'zh-hans': 'TuneIn 不支持所选的 Emby 显示语言。控制面板以英语显示。',
        'zh-hant': 'TuneIn 不支援所選的 Emby 顯示語言。控制面板以英文顯示。',
        'zh-hk': 'TuneIn 不支援所選的 Emby 顯示語言。控制面板以英文顯示。',
        'zh-tw': 'TuneIn 不支援所選的 Emby 顯示語言。控制面板以英文顯示。'
    };
    var partialTranslationNotices = {
        nl: 'Deze vertaling is onvolledig. Ontbrekende teksten worden in het Engels weergegeven.',
        fr: 'Cette traduction est incomplète. Les textes manquants sont affichés en anglais.',
        hi: 'यह अनुवाद अधूरा है। अनुपलब्ध पाठ अंग्रेज़ी में दिखाया जाता है।',
        it: 'Questa traduzione è incompleta. I testi mancanti sono visualizzati in inglese.',
        ko: '이 번역은 완성되지 않았습니다. 번역되지 않은 텍스트는 영어로 표시됩니다.',
        'pt-pt': 'Esta tradução está incompleta. Os textos em falta são apresentados em inglês.',
        ru: 'Этот перевод неполный. Отсутствующий текст отображается на английском языке.',
        es: 'Esta traducción está incompleta. Los textos que faltan se muestran en inglés.',
        sv: 'Översättningen är ofullständig. Text som saknas visas på engelska.',
        tr: 'Bu çeviri eksiktir. Eksik metinler İngilizce gösterilir.',
        'zh-cn': '此翻译尚未完成。缺少的文本以英语显示。',
        'zh-hans': '此翻译尚未完成。缺少的文本以英语显示。',
        'zh-tw': '此翻譯尚未完成。缺少的文字以英文顯示。',
        'zh-hant': '此翻譯尚未完成。缺少的文字以英文顯示。'
    };

    function normalizeLocale(value) {
        if (typeof value !== 'string') return null;
        var locale = value.trim().replace(/_/g, '-').toLowerCase();
        return /^[a-z]{2,3}(?:-[a-z0-9]{2,8})*$/.test(locale) ? locale : null;
    }

    function resolveLocale(requested, available) {
        var locales = Object.create(null);
        available.forEach(function (value) {
            var normalized = normalizeLocale(value);
            if (normalized) locales[normalized] = value;
        });
        var locale = normalizeLocale(requested);
        var script = locale && /^[a-z]{2,3}-[a-z]{4}(?:-|$)/.test(locale);
        while (locale) {
            if (Object.prototype.hasOwnProperty.call(locales, locale)) return locales[locale];
            var separator = locale.lastIndexOf('-');
            locale = separator < 0 || (script && locale.indexOf('-') === separator)
                ? null : locale.substring(0, separator);
        }
        return Object.prototype.hasOwnProperty.call(locales, 'en') ? locales.en : null;
    }

    function missingTranslationNotice(locale, fallback) {
        var resolved = resolveLocale(locale, Object.keys(missingTranslationNotices));
        return resolved ? missingTranslationNotices[resolved] : fallback;
    }

    function partialTranslationNotice(locale) {
        var resolved = resolveLocale(locale, Object.keys(partialTranslationNotices));
        return resolved ? partialTranslationNotices[resolved] :
            'This translation is incomplete. Missing text is shown in English.';
    }

    function placeholders(value) {
        var counts = Object.create(null);
        value.replace(/\{([a-zA-Z][a-zA-Z0-9_]*)\}/g, function (_, name) {
            counts[name] = (counts[name] || 0) + 1;
            return _;
        });
        return counts;
    }

    function matchingPlaceholders(source, translated) {
        var expected = placeholders(source);
        var actual = placeholders(translated);
        var expectedKeys = Object.keys(expected);
        var actualKeys = Object.keys(actual);
        return expectedKeys.length === actualKeys.length && expectedKeys.every(function (key) {
            return actual[key] === expected[key];
        });
    }

    function sourceKey(english, key) {
        if (Object.prototype.hasOwnProperty.call(english, key)) return key;
        var match = /^(.*)\.(zero|one|two|few|many|other)(?:_(zero|one|two|few|many|other))?$/.exec(key);
        if (!match) return null;
        var fallback = match[1] + '.other' + (match[3] ? '_other' : '');
        return Object.prototype.hasOwnProperty.call(english, fallback) ? fallback : null;
    }

    function validateCatalog(english, translated) {
        if (!translated || typeof translated !== 'object' || Array.isArray(translated))
            throw new Error('The translation catalog must be an object.');
        Object.keys(translated).forEach(function (key) {
            var source = sourceKey(english, key);
            if (!source)
                throw new Error('Unknown translation key: ' + key);
            var value = translated[key];
            if (typeof value !== 'string' || value.length === 0 || value.length > 10000)
                throw new Error('Invalid translation value: ' + key);
            if (!matchingPlaceholders(english[source], value))
                throw new Error('Translation placeholders do not match: ' + key);
        });
    }

    function translate(english, translated, key, fields) {
        var source = sourceKey(english, key);
        if (!source)
            throw new Error('Unknown localization key: ' + key);
        var template = translated && Object.prototype.hasOwnProperty.call(translated, key)
            ? translated[key] : english[source];
        return template.replace(/\{([a-zA-Z][a-zA-Z0-9_]*)\}/g, function (match, name) {
            return fields && Object.prototype.hasOwnProperty.call(fields, name) ? String(fields[name]) : match;
        });
    }

    function createContext(english, translated, locale) {
        validateCatalog(english, translated);
        var selected = normalizeLocale(locale) || 'en';
        var rules;
        if (typeof Intl.PluralRules === 'function') {
            try {
                rules = new Intl.PluralRules(selected);
            } catch (error) {
                if (!(error instanceof RangeError)) throw error;
                selected = 'en';
                rules = new Intl.PluralRules(selected);
            }
        } else {
            rules = { select: function (count) { return count === 1 ? 'one' : 'other'; } };
        }
        return {
            locale: selected,
            text: function (key, fields) {
                return translate(english, translated, key, fields);
            },
            pluralForm: function (count) {
                return rules.select(count);
            },
            forms: function (prefix) {
                var start = prefix + '.';
                return Object.keys(translated).filter(function (key) {
                    return key.indexOf(start) === 0 &&
                        /^(zero|one|two|few|many|other)(?:_(zero|one|two|few|many|other))?$/.test(key.substring(start.length));
                }).map(function (key) { return key.substring(start.length); });
            },
            plural: function (key, count, fields) {
                var form = key + '.' + rules.select(count);
                if (!sourceKey(english, form)) form = key + '.other';
                return translate(english, translated, form, fields);
            },
            number: function (value, options) {
                return new Intl.NumberFormat(selected, options).format(value);
            },
            date: function (value, options) {
                return new Intl.DateTimeFormat(selected, options).format(value);
            },
            renderStatic: function (root) {
                var skipped = [];
                root.querySelectorAll('[data-tunein-l10n]').forEach(function (element) {
                    var entries = JSON.parse(element.getAttribute('data-tunein-l10n'));
                    entries.forEach(function (entry) {
                        var kind = entry[0], slot = entry[1], key = entry[2];
                        var target = kind === 'text' ? element.childNodes[slot] : element;
                        if (!Object.prototype.hasOwnProperty.call(english, key) ||
                            (kind !== 'text' && kind !== 'attr') ||
                            (kind === 'attr' && ['label', 'aria-label', 'placeholder', 'title', 'alt'].indexOf(slot) < 0) ||
                            !target || (kind === 'text' && target.nodeType !== 3)) {
                            skipped.push(key);
                            return;
                        }
                        var current = kind === 'text' ? target.nodeValue : target.getAttribute(slot);
                        var records = renderedSlots.get(target);
                        if (!records) {
                            records = Object.create(null);
                            renderedSlots.set(target, records);
                        }
                        var recordKey = kind === 'text' ? '#text' : slot;
                        var record = records[recordKey];
                        if (!record) {
                            if (typeof current !== 'string' || current.trim() !== english[key]) {
                                skipped.push(key);
                                return;
                            }
                            record = records[recordKey] = { original: current, rendered: current, key: key };
                        }
                        if (record.key !== key || current !== record.rendered) {
                            skipped.push(key);
                            return;
                        }
                        var prefix = record.original.match(/^\s*/)[0];
                        var suffix = record.original.match(/\s*$/)[0];
                        var next = prefix + translate(english, translated, key) + suffix;
                        if (next !== current) {
                            if (kind === 'text') target.nodeValue = next;
                            else target.setAttribute(slot, next);
                        }
                        record.rendered = next;
                    });
                });
                return skipped;
            }
        };
    }

    return {
        partialTranslationNotice: partialTranslationNotice,
        resolveLocale: resolveLocale,
        missingTranslationNotice: missingTranslationNotice,
        validateCatalog: validateCatalog,
        translate: translate,
        createContext: createContext
    };
});
