define(['baseView', 'loading', 'jQuery', 'emby-input', 'emby-button', 'emby-checkbox', 'emby-scroller', 'emby-select', 'globalize', 'configurationpage?name=tuneinlocalization'], function (BaseView, loading, $, input, button, checkboxControl, scroller, selectControl, globalize, localization) {
    'use strict';
    var pluginId = '10b82431-f939-4507-a8e2-9509dd3fd6ae';
    var aiReviewPendingLocales = [
        'es', 'fr', 'hi', 'it', 'ja', 'ko', 'nl', 'pt-pt', 'ru', 'sv', 'tr',
        'zh-cn', 'zh-hans', 'zh-hant', 'zh-tw'
    ];
    var categories = [
        ['EnableFavorites', 'My Favorites'],
        ['EnableLocalRadio', 'Local Radio'], ['EnableMusic', 'Music'],
        ['EnableLanguage', 'By Language'], ['EnableLocation', 'By Location'],
        ['EnableTalk', 'Talk'], ['EnableSports', 'Sports'],
        ['EnablePodcasts', 'Podcasts']
    ];
    var refreshCategoryOrder = ['presets', 'local', 'music', 'language', 'location', 'talk', 'sports', 'podcast'];
    var selectors = [
        ['language', 'Languages', 'By Language', 'LanguageMode', true],
        ['location', 'Locations', 'By Location', 'LocationMode', true],
        ['music', 'Music', 'Music Genres', 'MusicMode', true],
        ['talk', 'TalkIds', 'Talk Topics', 'TalkMode'],
        ['sports', 'SportsIds', 'Sports & Leagues', 'SportsMode'],
        ['podcast', 'PodcastIds', 'Podcast Topics', 'PodcastsMode'],
        ['local', 'LocalCities', 'Local Cities and Regions', 'LocalMode', true]
    ];
    var filteringSettings = [
        'EnableLocalRadio', 'EnableMusic', 'EnableLanguage', 'EnableLocation', 'EnableTalk',
        'EnableSports', 'EnablePodcasts', 'EnableFavorites', 'Languages', 'Locations', 'Music',
        'LocalCities', 'LanguageMode', 'LocationMode', 'MusicMode', 'TalkMode', 'TalkIds',
        'SportsMode', 'SportsIds', 'PodcastsMode', 'PodcastIds', 'LocalMode', 'IncludeMusicSubgenres', 'LibraryLanguage'
    ];
    var progressiveSettings = [
        ['ProgressiveFirstEntries', '.progressiveFirstEntries', 10000, 50, 'first pass entries'],
        ['ProgressiveMinimumNewEntries', '.progressiveMinimumNewEntries', 10000, 500, 'minimum new entries'],
        ['ProgressiveMinimumGrowthPercent', '.progressiveMinimumGrowthPercent', 100, 25, 'minimum growth percentage'],
        ['ProgressiveMinimumIntervalSeconds', '.progressiveMinimumIntervalSeconds', 3600, 45, 'minimum interval'],
        ['ProgressiveMaximumPasses', '.progressiveMaximumPasses', 100, 100, 'maximum passes']
    ];
    var messages = {
        deleteChoices: {
            one: 'Delete {count} selected choice from {category}? This change will be applied when you save the settings.',
            other: 'Delete {count} selected choices from {category}? This change will be applied when you save the settings.'
        },
        selected: 'Selected: {choice}',
        selectorCoverage: '{category} coverage',
        selectorChoices: '{category} choices',
        selectorDelete: 'Delete selected items from {category}',
        selectorChooseDelete: 'Select items for delete from {category}',
        selectForDeletion: 'Select {choice} for deletion',
        addChoice: 'Add {choice}',
        browseChoices: 'Browse {category}',
        refreshCategory: 'Refresh {category}',
        reconcileCategory: 'Reconcile {category}',
        reconcileAction: 'Reconcile',
        categoryCounts: '{category} station counts',
        categoryInterval: '{category} refresh interval',
        categoryStatus: '{category}: {state}',
        countMatches: { one: '{count} match. Choose the entry to delete.', other: '{count} matches. Choose the entry to delete.' },
        noMatches: 'No TuneIn station entries match "{name}".',
        firstMatches: 'Showing the first {count} matches; enter more of the name to narrow them.',
        selectedStation: 'Selected "{name}" in {path}. Select Preview cleanup.',
        deleteStation: 'Remove only "{name}" (Emby item {reference}) from {scope}? Other placements remain; future discovery may add this entry again.',
        deleteEntries: {
            one_one: 'Remove {folders} folder and {stations} station entry from {scope}?',
            one_other: 'Remove {folders} folder and {stations} station entries from {scope}?',
            other_one: 'Remove {folders} folders and {stations} station entry from {scope}?',
            other_other: 'Remove {folders} folders and {stations} station entries from {scope}?'
        },
        progressAgo: 'progress {duration} ago',
        elapsed: 'elapsed {duration}',
        folders: { one: '{served}/{total} folder', other: '{served}/{total} folders' },
        pages: { one: '{count} page', other: '{count} pages' },
        foldersServed: { one: '{served} / {total} folder served', other: '{served} / {total} folders served' },
        catalogPages: { one: '{count} catalog page', other: '{count} catalog pages' },
        catalogPagesLimit: { one: '{count} catalog page (limit {limit})', other: '{count} catalog pages (limit {limit})' },
        categoriesChecked: { one: '{checked} / {total} category checked', other: '{checked} / {total} categories checked' },
        requested: ' (requested: {category})',
        automaticRetryInterrupted: '. Automatic retry {attempt} of {limit} after {phase} was interrupted',
        automaticRetryTimedOut: '. Automatic retry {attempt} of {limit} after {phase} timed out',
        durationHours: '{hours} hr {minutes} min',
        durationMinutes: '{minutes} min {seconds} sec',
        durationSeconds: '{seconds} sec',
        ago: '{duration} ago',
        queue: 'Waiting to refresh ({count}/2): {categories}',
        resultCategory: '{category} was interrupted. You can retry it or prioritize another category.',
        resultUnscoped: 'A channel-wide import was interrupted. Any category may need reconciliation; refresh all enabled categories.',
        recoveryDisabled: '{category} is disabled; its recovery remains outstanding.',
        recoveryUnassociated: 'A recovery record from an interrupted refresh is not linked to a category. It is retained; a matching refresh may resume it.',
        recoveryImportNote: 'Reconciliation runs a normal Emby import, not TuneIn cleanup. Emby may update existing items.',
        recoveryRecords: 'Outstanding recovery debts: {count}.',
        recoveryUnknownScope: 'An older channel-wide import has unknown scope. Its recovery record remains outstanding even after refreshing enabled categories.',
        recoveryConfigurationMismatch: 'Recovery belongs to a different saved configuration. Its records are preserved; refresh is unavailable until they are reviewed.',
        identityMigrationInterrupted: 'TuneIn kept the previous catalog identity because an unfinished import or settings save must be completed first. Browsing, refresh and cleanup are blocked. Restore and save the previous settings to continue; the existing checkpoint is preserved.',
        recoveryAffected: 'Affected categories: {categories}.',
        scheduleWaitingForRecovery: 'Scheduled refreshes are waiting for interrupted work to be reconciled. Retry the interrupted refresh, or refresh all enabled categories.',
        providerRequests: 'Provider requests: {started} attempts, {completed} successful',
        cacheHits: { one: '{count} cached page replay', other: '{count} cached page replays' },
        activeRequests: { one: '{count} active HTTP request', other: '{count} active HTTP requests' },
        rateLimitRetries: { one: '{count} rate-limit retry', other: '{count} rate-limit retries' },
        categoriesSkipped: { one: '{count} category unchanged', other: '{count} categories unchanged' },
        httpResult: '. TuneIn returned HTTP {code} ({reason})',
        cleanupRemoved: { one: '{removed} of {total} entry removed.', other: '{removed} of {total} entries removed.' },
        cleanupFailed: { one: '{count} entry could not be removed.', other: '{count} entries could not be removed.' },
        diagnosticBytes: { one: '{count} byte', other: '{count} bytes' },
        diagnosticLatest: 'Latest refresh: {details}',
        activeSnapshot: ' (active snapshot)',
        artworkInstalled: '{count} installed',
        artworkMatched: '{count} matched',
        artworkModified: '{count} modified',
        artworkAdded: '{count} added',
        recoveryChoice: '{previous} did not finish. Retry it first and queue {requested}, or refresh {requested} first without queuing a retry.',
        validChoice: 'Add a valid {category} choice or choose All.',
        importContents: 'Listings served: station entries {stationsServed} / {stationsTotal}; subfolder entries {foldersServed} / {foldersTotal}. Still in unserved listings: station entries {stationsPending}; subfolder entries {foldersPending}.',
        importLastFolder: ' Last newly served folder: station entries {stations}; subfolder entries {folders}.',
        importWarning: ' Entries can repeat across folders; served does not mean stored in Emby.',
        unreadablePacks: {
            one: '{count} saved pack could not be safely read or verified (for example, because an entry is linked, inaccessible, corrupt or from an older plugin version). They are not listed and may prevent new captures; use Delete all packs or remove the entry after checking it.',
            other: '{count} saved packs could not be safely read or verified (for example, because an entry is linked, inaccessible, corrupt or from an older plugin version). They are not listed and may prevent new captures; use Delete all packs or remove the entry after checking it.'
        },
        futureDatedPacks: {
            one: '{count} saved pack has a capture time in the future. Check the Emby server clock. These packs remain available and count toward storage limits; they expire seven days after their capture time.',
            other: '{count} saved packs have a capture time in the future. Check the Emby server clock. These packs remain available and count toward storage limits; they expire seven days after their capture time.'
        },
        pendingFolder: '[{reference}] {path}: station entries {stations}; subfolder entries {folders}',
        pendingOmitted: 'Additional folder details omitted: {count}',
        skippedLinks: { one: '. {count} malformed catalog link skipped', other: '. {count} malformed catalog links skipped' },
        skippedLinkDiagnostics: 'Skipped malformed TuneIn catalog links: {count}',
        importTimeouts: 'Import timeouts: {count}',
        recovered: ' (recovered)',
        partialImportAllowed: 'Import valid results with exclusions: allowed',
        partialImportOff: 'Import valid results with exclusions: off',
        resumedCheckpoint: 'Resumed from checkpoint saved at {time}',
        resumed: 'Resumed from checkpoint',
        pluginVersion: 'TuneIn plugin {version}',
        artworkError: 'Artwork upload failed: {error}',
        artworkConfirmError: 'Could not confirm artwork installation: {error}',
        artworkAffected: 'Affected enabled categories: {categories}.',
        artworkRefreshFailed: 'Pack installed, but artwork could not be applied to: {categories}.',
        artworkRefreshSuccess: 'Artwork reapply completed for existing folders in: {categories}. No catalog discovery or channel import was run.',
        scheduleConfirmation: '{category} will use this refresh schedule after you save: {schedule}. Emby\'s "Refresh Internet Channels" scheduled task also has a schedule and will keep running; each time it runs it refreshes all TuneIn categories, not only the ones scheduled here. Select Keep Both Schedules if that is okay, or Adjust Schedule to change this setting (or change the task\'s triggers in Advanced > Scheduled Tasks). TuneIn refresh schedules do not refresh any other Internet Channel in Emby, so both schedules may be needed.',
        artworkConfirmation: {
            one: '{name} — {scope}, {count} image. {scan}. Installing replaces the existing pack in {destination}.',
            other: '{name} — {scope}, {count} images. {scan}. Installing replaces the existing pack in {destination}.'
        },
        artworkScanClean: 'Clean',
        artworkScanNotScanned: 'Not scanned',
        artworkUploadHttpError: 'Artwork upload returned HTTP {code}',
        artworkFileSelected: 'Selected: {name}.',
        artworkChecked: 'Last checked: {time}. Results may have changed since then.',
        artworkCheckedDeferred: 'Automatic artwork checks deferred. Last checked: {time}. Results may have changed since then.',
        selectorLoadHttpError: 'Could not load choices from TuneIn (HTTP {code}). Retry this branch.',
        selectorLoadError: 'Could not load choices from TuneIn. Retry this branch.',
        selectorIncomplete: 'Some TuneIn links could not be shown; this branch is incomplete.',
        savedLabelsUnavailable: 'Some saved choices could not be translated. Showing their saved names.',
        browsingNotConfigured: 'The TuneIn catalog refresh is unavailable until Global Settings have been reviewed and saved.',
        lockSaving: 'Saving and locking settings...',
        lockUpdating: 'Updating settings lock...',
        lockMaintenance: 'Settings cannot be changed while maintenance is active.',
        lockRefresh: 'Settings cannot be changed while catalog refresh is active.',
        lockUnavailable: 'Settings are unavailable until refresh status is available.',
        lockReading: 'Reading settings lock...',
        lockChangeFailed: 'Could not change the settings lock. Checking the server again.',
        lockConfirmFailed: 'Could not confirm the settings lock. Reopen this page to retry.',
        lockReadFailed: 'Could not read the settings lock. Retrying automatically.',
        ready: 'Ready: {description}',
        needed: 'Needed: {description}',
        overall: ' - Overall: {status}',
        categoryNeedsReconciliation: '{status} (reconciliation needed)',
        categoryNoLanguageStations: '{status} (TuneIn lists no stations for the selected languages)',
        countPartial: '{count} (partial)',
        countLastKnown: '{count} (last known)',
        discoveryChecked: 'Discovery checked at {time}',
        discoveryCheckedPartial: 'Discovery checked at {time}; skipped branches make this a lower bound.',
        inventoryChecked: 'Emby inventory checked at {time}',
        inventoryErrorWithTime: 'Last successful inventory check: {time}. {error}',
        refreshStartError: 'Could not start refresh. Check the current status before retrying.',
        refreshCancelError: 'Could not cancel refresh. Check the current status before retrying.',
        progressiveValidation: 'Use a whole number from 1 to {maximum} for {setting}.',
        unknownBackupStatus: 'Unknown backup status: {status}. Check Scheduled Tasks before cleanup.',
        importingOnly: 'Importing only {category}',
        storedLibraryMatched: 'Stored folder membership observed',
        storedLibraryUnconfirmed: 'Stored folder membership differs; unconfirmed because Emby may still be updating',
        storedLibraryUnavailable: 'Stored folder membership unavailable or ambiguous; unconfirmed'
    };
    var stateLabels = {
        NeverRun: 'Never run', Running: 'Running', Completed: 'Completed', Partial: 'Partial',
        Limited: 'Limited', Error: 'Error', Failed: 'Failed', TimedOut: 'Timed out',
        Cancelled: 'Cancelled', BaselineRequired: 'Baseline required', Imported: 'Imported',
        Unchanged: 'Unchanged', Incomplete: 'Incomplete', Queued: 'Queued', Preparing: 'Preparing',
        Discovering: 'Discovering', Importing: 'Importing', 'Preparing import': 'Preparing import',
        'Observing stored library': 'Observing stored library',
        'Finishing refresh': 'Finishing refresh', 'Cancelling and draining': 'Cancelling and draining',
        'Import deadline reached; draining': 'Import deadline reached; draining',
        'No recorded refresh': 'No recorded refresh', 'Partial (applied)': 'Partial (applied)',
        'Partial (unchanged)': 'Partial (unchanged)', 'Incomplete (left unchanged)': 'Incomplete (left unchanged)',
        'Incomplete (catalog links skipped)': 'Incomplete (catalog links skipped)',
        'Checked (not applied)': 'Checked (not applied)', 'Status unavailable': 'Status unavailable',
        'Limited (imported)': 'Limited (imported)', 'Limited (unchanged)': 'Limited (unchanged)',
        'Incomplete (cleanup needs refresh)': 'Incomplete (cleanup needs refresh)', 'Timed out': 'Timed out',
        'Stopped and drained': 'Stopped and drained', 'No enabled categories': 'No enabled categories',
        'Discovery incomplete; existing library left unchanged': 'Discovery incomplete; existing library left unchanged',
        'Discovery incomplete; interrupted import requires recovery': 'Discovery incomplete; interrupted import requires recovery',
        'Partial refresh completed; valid updates applied, rejected entries excluded': 'Partial refresh completed; valid updates applied, rejected entries excluded',
        'Partial refresh completed; incomplete categories left unchanged': 'Partial refresh completed; incomplete categories left unchanged',
        'Partial refresh completed; merged library unchanged': 'Partial refresh completed; merged library unchanged',
        'Limited catalog imported; existing in-scope entries retained': 'Limited catalog imported; existing in-scope entries retained',
        'Limited discovery completed; compatible catalog retained': 'Limited discovery completed; compatible catalog retained',
        'Discovery timed out; checkpoint saved': 'Discovery timed out; checkpoint saved',
        'Discovery timed out before a checkpoint was saved': 'Discovery timed out before a checkpoint was saved',
        'Import timed out; not retried automatically; refresh manually to reconcile': 'Import timed out; not retried automatically; refresh manually to reconcile',
        'Correct the discovery deadline to a value from 2 to 48 hours before refreshing': 'Correct the discovery deadline to a value from 2 to 48 hours before refreshing',
        'Correct Max Station Count to blank or a value from 5 to 10000 before refreshing': 'Correct Max Station Count to blank or a value from 5 to 10000 before refreshing',
        'Correct Max Station Count to blank or a value from 5 to 100000 before refreshing': 'Correct Max Station Count to blank or a value from 5 to 100000 before refreshing',
        'Correct consecutive HTTP 429 retries to a value from 0 to 10 before refreshing': 'Correct consecutive HTTP 429 retries to a value from 0 to 10 before refreshing',
        'Needs refresh (music subgenre setting changed)': 'Needs refresh (music subgenre setting changed)',
        'Needs refresh (category settings changed)': 'Needs refresh (category settings changed)',
        'Incomplete (language unchanged)': 'Incomplete (language unchanged)',
        'Correct maximum simultaneous catalog requests to a value from 1 to 4 before refreshing': 'Correct maximum simultaneous catalog requests to a value from 1 to 4 before refreshing',
        'Correct HTTP 403 retries to a value from 1 to 20 before refreshing': 'Correct HTTP 403 retries to a value from 1 to 20 before refreshing',
        'Select Refresh all enabled categories to build the catalog baseline first': 'Select Refresh all enabled categories to build the catalog baseline first'
    };
    var categoryLabels = {
        'My Favorites': 'My Favorites', 'Local Radio': 'Local Radio', Music: 'Music',
        'By Language': 'By Language', 'By Location': 'By Location', Talk: 'Talk',
        Sports: 'Sports', Podcasts: 'Podcasts', 'All categories': 'All categories'
    };
    var activityLabels = {
        'Waiting for refresh state': 'Waiting for refresh state',
        'Import deadline reached; waiting for active work to stop': 'Import deadline reached; waiting for active work to stop',
        'Attempt deadline reached; waiting for active work to stop': 'Attempt deadline reached; waiting for active work to stop',
        'Reusing staged catalog without discovery': 'Reusing staged catalog without discovery',
        'TuneIn catalog response deadline reached': 'TuneIn catalog response deadline reached',
        'TuneIn response deadline reached; waiting for the request to stop': 'TuneIn response deadline reached; waiting for the request to stop',
        'Waiting for TuneIn catalog response': 'Waiting for TuneIn catalog response',
        'Waiting for TuneIn retry delay': 'Waiting for TuneIn retry delay'
    };
    var englishTables = {
        messages: messages,
        stateLabels: stateLabels,
        categoryLabels: categoryLabels,
        activityLabels: activityLabels
    };
    var englishCatalog;
    var activeLocalization;

    function setLocalization(context) {
        activeLocalization = context;
        function translatedTable(name) {
            var result = {};
            Object.keys(englishTables[name]).forEach(function (key) {
                var original = englishTables[name][key];
                if (typeof original === 'string') {
                    result[key] = context ? context.text(name + '.' + key) : original;
                } else {
                    result[key] = {};
                    var forms = Object.keys(original);
                    if (context) context.forms(name + '.' + key).forEach(function (form) {
                        if (forms.indexOf(form) < 0) forms.push(form);
                    });
                    forms.forEach(function (form) {
                        result[key][form] = context ? context.text(name + '.' + key + '.' + form) : original[form];
                    });
                }
            });
            return result;
        }
        messages = translatedTable('messages');
        stateLabels = translatedTable('stateLabels');
        categoryLabels = translatedTable('categoryLabels');
        activityLabels = translatedTable('activityLabels');
        messagePluralRules = context ? { select: context.pluralForm } :
            (typeof Intl.PluralRules === 'function' ? new Intl.PluralRules('en') :
                { select: function (value) { return value === 1 ? 'one' : 'other'; } });
    }

    function currentLocale() {
        var value;
        try {
            value = globalize && typeof globalize.getCurrentLocale === 'function'
                ? globalize.getCurrentLocale() : null;
        } catch (error) {
            console.error('Unable to read the Emby interface language.', error);
        }
        if (!value && document.documentElement) value = document.documentElement.lang;
        if (!value && typeof navigator !== 'undefined') value = navigator.language;
        value = typeof value === 'string' ? value.trim().replace(/_/g, '-') : '';
        return /^[a-z]{2,3}(?:-[a-z0-9]{2,8})*$/i.test(value) ? value : 'en';
    }

    function loadLocalization(instance, generation) {
        var locale = currentLocale();
        var timeout;
        function getCatalog(name, bundled) {
            return ApiClient.ajax({
                type: 'GET', dataType: 'json',
                url: ApiClient.getUrl('TuneIn/Localization/' + encodeURIComponent(name),
                    bundled ? { Bundled: true } : {})
            });
        }
        var deadline = new Promise(function (_, reject) {
            timeout = setTimeout(function () { reject(new Error('Translation loading timed out.')); }, 5000);
        });
        var english = getCatalog('en', true);
        var bundled = getCatalog(locale, true);
        var installed = getCatalog(locale, false).then(function (catalog) {
            return { catalog: catalog };
        }, function (error) {
            return { error: error };
        });
        return Promise.race([Promise.all([english, bundled, installed]), deadline]).then(function (catalogs) {
            if (generation !== instance.localizationGeneration) return false;
            if (!catalogs[0] || catalogs[0].schemaVersion !== 1 || catalogs[0].locale !== 'en' ||
                !catalogs[0].strings || !catalogs[1] || catalogs[1].schemaVersion !== 1 || !catalogs[1].strings)
                throw new Error('Invalid TuneIn localization response.');
            englishCatalog = catalogs[0].strings;
            localization.validateCatalog(englishCatalog, catalogs[1].strings);
            var override = catalogs[2].catalog;
            var overrideError = catalogs[2].error;
            if (override && (override.schemaVersion !== 1 || !override.strings)) {
                overrideError = new Error('Invalid installed translation catalog.');
                override = null;
            }
            if (override) {
                try {
                    localization.validateCatalog(englishCatalog, override.strings);
                } catch (error) {
                    overrideError = error;
                    override = null;
                }
            }
            var strings = Object.assign({}, catalogs[1].strings, override ? override.strings : {});
            var context = localization.createContext(englishCatalog, strings, locale);
            setLocalization(context);
            var skipped = context.renderStatic(instance.view);
            if (skipped.length) console.error('TuneIn could not localize some changed dashboard labels.', skipped);
            var notice = instance.view.querySelector('.tuneInLocalizationNotice');
            var resolved = override && override.locale || catalogs[1].locale;
            var reviewLocale = localization.resolveLocale(catalogs[1].locale || '', aiReviewPendingLocales);
            var noticeText = !/^en(?:-|$)/i.test(locale) && reviewLocale
                ? context.text('localization.missingTranslation')
                : !/^en(?:-|$)/i.test(locale) && /^en(?:-|$)/i.test(resolved || '')
                ? localization.missingTranslationNotice(locale, context.text('localization.missingTranslation')) : '';
            if (!/^en(?:-|$)/i.test(locale) && !reviewLocale && !noticeText) {
                var covered = Object.assign({},
                    /^en(?:-|$)/i.test(catalogs[1].locale || '') ? {} : catalogs[1].strings,
                    override && !/^en(?:-|$)/i.test(override.locale || '') ? override.strings : {});
                if (Object.keys(englishCatalog).some(function (key) {
                    return !Object.prototype.hasOwnProperty.call(covered, key);
                })) noticeText = localization.partialTranslationNotice(locale);
            }
            if (overrideError) {
                console.error('Unable to load installed TuneIn translations; using bundled translations.', overrideError);
                noticeText += (noticeText ? ' ' : '') + context.text('localization.overrideUnavailable');
            }
            notice.hidden = !noticeText;
            notice.textContent = noticeText;
            return true;
        }).catch(function (error) {
            if (generation !== instance.localizationGeneration) return false;
            console.error('Unable to load TuneIn translations; using English.', error);
            setLocalization(null);
            if (englishCatalog) localization.createContext(englishCatalog, {}, 'en').renderStatic(instance.view);
            var notice = instance.view.querySelector('.tuneInLocalizationNotice');
            notice.textContent = 'Could not load TuneIn translations. The panel is shown in English.';
            notice.hidden = false;
            return true;
        }).finally(function () { clearTimeout(timeout); });
    }

    function localizationText(key, fallback, fields) {
        return activeLocalization ? activeLocalization.text('localization.' + key, fields) :
            interpolateMessage(fallback, fields);
    }

    var displayTextKeys = {
        "By Language": "display.a646a59522b960445d00",
        "By Location": "display.26a6b7d89c9cc88a73ec",
        "Music Genres": "display.86dc7495f145e28e3c28",
        "Talk Topics": "display.1d02295c034426e52b4c",
        "Sports & Leagues": "display.1f64e52046da29d1e875",
        "Podcast Topics": "display.e8f56d920a3aab962715",
        "Local Cities and Regions": "display.3ba07abdf64933c2c53b",
        "All": "display.a52ace420f2175d08b15",
        "Selected only": "display.e624c53041d062c32bcc",
        "Latest discovery (filtered)": "display.2388acb2073d6cc83b50",
        "In Emby": "display.ebc792edb749a97e680e",
        "Not in latest discovery": "display.ea37dbfe1cffd830216c",
        "Schedule: Off": "display.ed8938538ec1e8a82885",
        "Every 6 hours": "display.7baa20dcbad6f74b3acb",
        "Every 12 hours": "display.9a289972dd1e2235e1b2",
        "Daily": "display.b36c2611dcdfa190ede8",
        "Weekly": "display.2975132481a7a6957cfa",
        "Every 30 days": "display.a9d791c2cc2eac1e6982",
        "Select Items for Delete": "display.8e0e3b18d8f42f0834ad",
        "Delete Selected Items": "display.88176c1ea4f4fd7e3581",
        "Cancel": "display.19766ed6ccb2f4a32778",
        "Add": "display.9fd728c66c9a256b1214",
        "Retry": "display.942087cc2d41e01304b7",
        "Refresh": "display.0e91610117029a62a478",
        "Refreshing": "display.f92e2ad582c0e13f47db",
        "Station filtering enabled": "display.27d3ff45f194755a255f",
        "Enable TuneIn Station Filtering": "display.e1af8fa42530280ad232",
        "An eligible category is enabled": "display.0845987fcd82ca176a59",
        "Enable an eligible audio category": "display.5bddcdd168cc0dab1317",
        "Category requirements configured": "display.0a15c20294c56121cd3f",
        "Complete the category requirements below": "display.3f8f9e4860c282712edd",
        "Settings saved": "display.74a7f53bad3999738fb6",
        "Save your settings": "display.bb446b5f50a84afdfc4e",
        "TuneIn channel registered": "display.a5e4c11569fd00137afb",
        "TuneIn channel not registered yet; restart Emby and check plugin registration": "display.1b766aa97e56c04a7bff",
        "Waiting to check TuneIn channel registration": "display.dac38735deac4e50b54a",
        "First catalog refresh completed": "display.9c108dbd43d337d5add9",
        "Complete the first catalog refresh": "display.6b4a50cdcc5f4f3f7fba",
        "Waiting to check the first catalog refresh": "display.d7610514560ed86ed027",
        "Not checked": "display.d16948e73a6800900e89",
        "Not recorded": "display.b37c7879f6c359f633ed",
        "Add at least one enabled saved city or region for Local Radio, or choose coordinates.": "display.2314b2cafdd72751b47c",
        "Choose coordinates or regions for Local Radio.": "display.094ecf8ead0ee475b8ff",
        "Enter finite latitude (-90..90), longitude (-180..180), separated by a comma.": "display.366754060a8035755ee0",
        "Enter a TuneIn username for My Favorites.": "display.138ce43db4f9a08d4d8d"
    };

    function displayText(value) {
        return activeLocalization && Object.prototype.hasOwnProperty.call(displayTextKeys, value)
            ? activeLocalization.text(displayTextKeys[value]) : value;
    }

    function localizedText(key, fallback, fields) {
        return activeLocalization ? activeLocalization.text(key, fields) : interpolateMessage(fallback, fields);
    }
    var statusSuffixKeys = {
        '; automatic interruption retry limit reached': "inline.8a7f2ed8e1ea72e8ecca",
        ' (TuneIn rate limit reached; wait before retrying or increase the API request interval)': "inline.851eaaa44b23e7080b74",
        ' (maximum rate-limit wait per refresh exceeded; retry later or increase the limit)': "inline.d91be226e985fd3180f1"
    };
    var serverMessageKeys = {
        'The saved DiagnosticsIssueRepository setting is invalid. Correct its GitHub owner/repo value before reporting. Local capture and download are still available.': "inline.baaf714377faf5e58577",
        'No reporting repository is configured. Choose and save a GitHub issue repository in settings. Local capture and download are still available.': "inline.ea3e448e4902f13b20ff",
        'The diagnostic storage operation failed because private storage could not be verified or accessed. Check its permissions, parent directory, available space and filesystem support. Existing permissions are not changed; remove unsafe or unreadable entries only after checking them.': "inline.87e005f726d00cd0ba29",
        'The artwork folder is a symbolic link or reparse point.': "inline.b333657a15b4d4c92c59",
        'Import needs reconciliation': "inline.4a0b540f473008630fd2",
        'Emby inventory service unavailable': "inline.2a2d06dca7553c582adb",
        'Emby inventory read failed; check server log': "inline.e814ea1071b380c063a1",
        'No verified generated entries were found in the selected cleanup scope.': "inline.a876b70111733835a70a",
        'Stopping cleanup; current removals must finish.': "inline.5173b3a15a2a38f8c63b",
        'Cleanup stopped before completing. Review the server log and preview again if needed.': "inline.abe1e717e5f4274809e7",
        'Cleanup stopped. Removed entries cannot be restored by stopping. Preview again to remove remaining entries. Run Refresh all enabled categories to rebuild the catalog.': "inline.644a0e5306a257b14d8f",
        'Cleanup stopped. Removed entries cannot be restored by stopping. Preview again to remove remaining entries. Other category snapshots were retained. A refresh can recreate enabled categories.': "inline.199e54f6913b76f52de9",
        'Run Refresh all enabled categories to rebuild the catalog.': "inline.006a08b57655e4a32143",
        'Other category snapshots were retained. A refresh can recreate enabled categories.': "inline.63f956bf5e4a92d5b1e9",
        'No compatible baseline was retained. Run Refresh all enabled categories to rebuild the catalog.': "inline.dfa49aaaaf4e88b017c2",
        'Station entry removed, but the retained snapshot could not be updated. Review the server log.': "inline.fd7915f1d081669d4e8b",
        'Station removal stopped. Review the server log.': "inline.0361d65e11364c62f681",
        'Only the referenced station entry was removed. Future discovery may add it again; no exclusion was saved.': "inline.b649cb3c7def481a21af",
        'Station entry was not removed; its retained snapshot is unchanged.': "inline.b9348e5ea9fe4e5a2410"
    };
    function serverMessageText(value) {
        if (!value) return value;
        if (Object.prototype.hasOwnProperty.call(serverMessageKeys, value))
            return localizedText(serverMessageKeys[value], value);
        var unverified = /^(\d+) unverified entries will be left alone\.$/.exec(value);
        if (unverified)
            return localizedText("inline.907ce5b9ab84839d481f", '{count} unverified entries will be left alone.', { count: unverified[1] });
        return value;
    }

    var messagePluralRules = typeof Intl.PluralRules === 'function'
        ? new Intl.PluralRules('en') : { select: function (value) { return value === 1 ? 'one' : 'other'; } };
    function formattedNumber(value, options) {
        return activeLocalization ? activeLocalization.number(value, options) :
            new Intl.NumberFormat(undefined, options).format(value);
    }
    function interpolateMessage(template, fields) {
        return template.replace(/\{(\w+)\}/g, function (match, name) {
            return fields && Object.prototype.hasOwnProperty.call(fields, name) ? String(fields[name]) : match;
        });
    }
    function formatMessage(key, fields, count) {
        var template = messages[key];
        if (typeof template !== 'string')
            template = template[messagePluralRules.select(count)] || template.other;
        return interpolateMessage(template, fields);
    }
    function statusLabel(value) {
        if (!value) return value;
        if (Object.prototype.hasOwnProperty.call(stateLabels, value)) return stateLabels[value];
        var result = value;
        var timedOut = /^Timed out during (.+?); not retried automatically/.exec(result);
        if (timedOut)
            result = localizedText("inline.fcfadd278dcfc1c00b71", 'Timed out during {phase}; not retried automatically', { phase: statusLabel(timedOut[1]) })
                + result.substring(timedOut[0].length);
        Object.keys(statusSuffixKeys).forEach(function (suffix) {
            if (result.slice(-suffix.length) === suffix)
                result = statusLabel(result.slice(0, -suffix.length)) + localizedText(statusSuffixKeys[suffix], suffix);
        });
        return result;
    }
    function storedLibraryLabel(value) {
        return value === 'matched' ? messages.storedLibraryMatched :
            value === 'unconfirmed' ? messages.storedLibraryUnconfirmed :
            value === 'unavailable' ? messages.storedLibraryUnavailable : null;
    }
    function categoryLabel(value) {
        return value && (Object.prototype.hasOwnProperty.call(categoryLabels, value) ? categoryLabels[value] : value);
    }
    function categoryName(key) {
        return categoryLabel(({ local: 'Local Radio', music: 'Music', language: 'By Language', location: 'By Location',
            talk: 'Talk', sports: 'Sports', podcast: 'Podcasts', presets: 'My Favorites' })[key] || key);
    }
    function activityLabel(value) {
        if (!value) return value;
        if (Object.prototype.hasOwnProperty.call(activityLabels, value)) return activityLabels[value];
        var match = /^Importing only (.+)$/.exec(value);
        return match ? formatMessage('importingOnly', { category: categoryLabel(match[1]) }) : value;
    }
    function limitReasonLabel(reason, limits) {
        if (!reason) return '';
        if (Array.isArray(limits) && limits.length) {
            var labels = limits.map(function (limit) {
                if (!limit || !Number.isInteger(limit.Value) || limit.Value < 0) return null;
                if (limit.Code === 'StationCount')
                    return localizedText("inline.c06ad8616ac44890af10", 'Max Station Count {count} reached (per top-level category)', { count: formattedNumber(limit.Value) });
                if (limit.Code === 'TraversalDepth')
                    return localizedText("inline.ccecff56f279b8e0967d", 'TuneIn traversal depth limit {depth} reached (including pagination)', { depth: formattedNumber(limit.Value) });
                return null;
            });
            return labels.every(Boolean) ? labels.join('; ') : reason;
        }
        return String(reason).split('; ').map(function (part) {
            var station = /^Max Station Count (\d+) reached \(per top-level category\)$/.exec(part);
            if (station)
                return localizedText("inline.c06ad8616ac44890af10", 'Max Station Count {count} reached (per top-level category)', { count: station[1] });
            var depth = /^TuneIn traversal depth limit (\d+) reached \(including pagination\)$/.exec(part);
            if (depth)
                return localizedText("inline.ccecff56f279b8e0967d", 'TuneIn traversal depth limit {depth} reached (including pagination)', { depth: depth[1] });
            return part;
        }).join('; ');
    }
    function localDate(value) {
        var date = new Date(value);
        return isFinite(date.getTime()) ? date.toLocaleString(activeLocalization ? activeLocalization.locale : undefined) : value;
    }

    function showProgressivePacing(instance) {
        instance.view.querySelector('.progressivePacing').hidden =
            !instance.view.querySelector('.enableDiscoveryProgressiveImport').checked;
    }

    function filteringSnapshot(config) {
        return filteringSettings.map(function (key) {
            return key === 'IncludeMusicSubgenres' ? config[key] !== false
                : key === 'LibraryLanguage' ? (config[key] || 'en') : config[key];
        });
    }

    function normalizeLocalSource(source) {
        return typeof source === 'string' ? source.trim().toLowerCase() : '';
    }

    function selectorMode(instance, spec) {
        if (spec[0] === 'local') return 'selected';
        var mode = instance.config[spec[3]];
        if (typeof mode === 'string' && /^(all|selected)$/i.test(mode)) return mode.toLowerCase();
        if (spec[4] && mode) return 'selected';
        return spec[4] && (instance.config[spec[1]] || []).length ? 'selected' : 'all';
    }

    function feedbackMessage(element, text, error) {
        if (element.textContent !== text) element.textContent = text;
        element.setAttribute('data-error', String(!!error && !!text));
    }

    function diagnosticsRequest(route, data, params) {
        var options = { type: data ? 'POST' : 'GET', dataType: 'json',
            url: ApiClient.getUrl('TuneIn/Diagnostics' + route, params) };
        if (data) {
            options.contentType = 'application/json';
            options.data = JSON.stringify(data);
        }
        return ApiClient.ajax(options);
    }

    function diagnosticsCurrent(instance, state) {
        return instance.refreshVisible && instance.diagnostics === state && instance.viewEpoch === state.epoch;
    }

    function diagnosticsMessage(instance, text, error) {
        feedbackMessage(instance.view.querySelector('.diagnosticsMessage'), text, error);
    }

    function diagnosticsRepositoryValid(value) {
        return /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?\/[A-Za-z0-9._-]{1,100}(?![\s\S])/.test(value) &&
            !/\.git$/i.test(value) && !/\/\.{1,2}$/.test(value);
    }

    function diagnosticsDestinationValue(instance) {
        var choice = instance.view.querySelector('.diagnosticsDestination').value;
        return choice === 'custom' ? instance.view.querySelector('.diagnosticsCustomRepository').value : choice;
    }

    function diagnosticsSavedRepository(instance) {
        return instance.config && instance.config.DiagnosticsIssueRepository || '';
    }

    function diagnosticsDestinationPending(instance) {
        return (diagnosticsDestinationValue(instance) || '').toLowerCase() !== diagnosticsSavedRepository(instance).toLowerCase();
    }

    // The reporting destination is saved on its own, so the settings lock does not apply to it.
    function diagnosticsRepositoryBlocked(instance) {
        return !instance.config || !instance.diagnostics || !!instance.diagnostics.repositorySaving || !!instance.saving;
    }

    function diagnosticsRepositoryControls(instance) {
        var view = instance.view, blocked = diagnosticsRepositoryBlocked(instance);
        view.querySelector('.diagnosticsDestination').disabled = blocked;
        var valid = diagnosticsDestinationFeedback(instance);
        view.querySelector('.diagnosticsRepositorySave').disabled = blocked || !valid || !diagnosticsDestinationPending(instance);
    }

    function diagnosticsDestinationFeedback(instance) {
        var view = instance.view, custom = view.querySelector('.diagnosticsDestination').value === 'custom';
        var input = view.querySelector('.diagnosticsCustomRepository');
        var invalid = custom && !diagnosticsRepositoryValid(input.value);
        view.querySelector('.diagnosticsCustomContainer').hidden = !custom;
        input.disabled = diagnosticsRepositoryBlocked(instance) || !custom;
        if (invalid) input.setAttribute('aria-invalid', 'true');
        else input.removeAttribute('aria-invalid');
        feedbackMessage(view.querySelector('.diagnosticsDestinationStatus'), invalid
            ? localizedText("inline.90ac991b5e5947f05907", 'Invalid GitHub repository. Enter a valid owner/repo, or choose another destination.')
            : '', invalid);
        return !invalid;
    }

    function diagnosticsDestinationChanged(instance) {
        diagnosticsRepositoryControls(instance);
        feedbackMessage(instance.view.querySelector('.diagnosticsRepositorySaveStatus'), '');
        var state = instance.diagnostics;
        if (!state) return;
        var pending = diagnosticsDestinationPending(instance);
        state.destinationPending = pending;
        state.listVersion++;
        diagnosticsClearPreview(instance);
        diagnosticsMessage(instance, pending ? localizedText("inline.02bb6b5e512910f4e732", 'Save the repository, then select the pack again to review the draft.') : '');
    }

    function diagnosticsSetDestination(instance, value) {
        var view = instance.view, select = view.querySelector('.diagnosticsDestination');
        var known = ['MediaBrowser/TuneIn', 'oconnoradv/EmbyTuneIn'].find(function (item) {
            return typeof value === 'string' && item.toLowerCase() === value.toLowerCase();
        });
        select.value = !value ? '' : known || 'custom';
        view.querySelector('.diagnosticsCustomRepository').value = value && !known ? value : '';
        diagnosticsRepositoryControls(instance);
    }

    function diagnosticsSaveRepository(instance) {
        var state = instance.diagnostics, view = instance.view, config = instance.config;
        if (!state || !diagnosticsCurrent(instance, state) || diagnosticsRepositoryBlocked(instance) ||
            view.querySelector('.diagnosticsRepositorySave').disabled) return;
        var value = diagnosticsDestinationValue(instance) || '';
        var status = view.querySelector('.diagnosticsRepositorySaveStatus');
        state.repositorySaving = true;
        state.listVersion++;
        diagnosticsClearPreview(instance);
        diagnosticsRepositoryControls(instance);
        feedbackMessage(status, localizedText("inline.2b50b91d96fa20978259", 'Saving the reporting repository...'));
        return diagnosticsRequest('/Repository', { Repository: value, ExpectedRepository: diagnosticsSavedRepository(instance) })
            .then(function (result) {
                if (!diagnosticsCurrent(instance, state) || instance.config !== config) return;
                config.DiagnosticsIssueRepository = value || null;
                if (instance.savedFilteringConfig) instance.savedFilteringConfig.DiagnosticsIssueRepository = value || null;
                state.destinationPending = diagnosticsDestinationPending(instance);
                diagnosticsApplyList(instance, result);
                feedbackMessage(status, localizedText("inline.fe36b9524b2927235bbc", 'Repository saved. Other settings and the settings lock were not changed.'));
                if (!state.storageError && !state.reportingError)
                    diagnosticsMessage(instance, localizedText("inline.0ab83bee535fecf5aaed", 'Select the pack again to review the draft for the saved repository.'));
            }).catch(function () {
                if (diagnosticsCurrent(instance, state))
                    feedbackMessage(status, localizedText("inline.4500896096aeaa2a834f", 'Could not save the repository. It may have been changed in another session; reload the page and try again.'), true);
            }).finally(function () {
                if (!diagnosticsCurrent(instance, state)) return;
                state.repositorySaving = false;
                diagnosticsRepositoryControls(instance);
                diagnosticsControls(instance);
                if (state.listAgain) { state.listAgain = false; diagnosticsLoad(instance); }
            });
    }

    // Another tab may have saved the repository; follow the server's persisted value and keep any unsaved choice.
    function diagnosticsSyncSavedRepository(instance, result) {
        var state = instance.diagnostics, config = instance.config;
        if (!config || state.repositorySaving || !Object.prototype.hasOwnProperty.call(result, 'SavedRepository')) return;
        var saved = typeof result.SavedRepository === 'string' && result.SavedRepository ? result.SavedRepository : null;
        if ((config.DiagnosticsIssueRepository || null) === saved) return;
        var keepChoice = state.destinationPending;
        config.DiagnosticsIssueRepository = saved;
        if (instance.savedFilteringConfig) instance.savedFilteringConfig.DiagnosticsIssueRepository = saved;
        if (!keepChoice) diagnosticsSetDestination(instance, saved);
        state.destinationPending = diagnosticsDestinationPending(instance);
        diagnosticsRepositoryControls(instance);
        feedbackMessage(instance.view.querySelector('.diagnosticsRepositorySaveStatus'),
            localizedText("inline.07be2228bef2bd26e73f", 'The saved repository was changed in another session and is now {repository}.', { repository: saved || localizedText("inline.9f33f06843e745c0bda6", 'not configured') }));
    }

    function diagnosticsClearDraftLink(instance) {
        var link = instance.view.querySelector('.diagnosticsDraftLink');
        link.hidden = true;
        link.removeAttribute('href');
    }

    function diagnosticsResetReview(instance) {
        instance.view.querySelector('.diagnosticsReviewed').checked = false;
        diagnosticsClearDraftLink(instance);
        instance.diagnostics.reviewVersion++;
    }

    function diagnosticsControls(instance) {
        var state = instance.diagnostics, view = instance.view, pack = state.preview;
        var scope = view.querySelector('#diagnosticsScope').value;
        var recording = (state.recordings || []).find(function (item) { return item.Scope === scope; });
        var running = recording && recording.State === 'recording';
        var reporting = !state.destinationPending && !state.repositorySaving && !!pack && !!pack.Repository && !pack.ReportingError && !!pack.DraftUrl &&
            pack.Repository === state.repository && !state.reportingError &&
            diagnosticsValidUrl(pack.DraftUrl, pack.Repository, pack);
        view.querySelector('.diagnosticsCapture').disabled = !!state.busy || !!state.storageError ||
            (scope === 'catalog' ? !state.latest || !state.captureAvailable : !!state.recordingStorageUnavailable || !recording || running || recording.State === 'clock_error');
        view.querySelector('.diagnosticsStart').disabled = !!state.busy || !!state.recordingStorageUnavailable || !!running;
        view.querySelector('.diagnosticsStop').disabled = !!state.busy || !!state.recordingStorageUnavailable || !running;
        view.querySelector('.diagnosticsDeleteRecording').disabled = !!state.busy || !!state.recordingStorageUnavailable || !recording || !!running;
        view.querySelector('.diagnosticsDeleteAllRecordings').disabled = !!state.busy ||
            !state.recordingStorageUnavailable && !(state.recordings || []).length;
        view.querySelector('.diagnosticsRecording').hidden = scope === 'catalog';
        view.querySelector('.diagnosticsLatest').hidden = scope !== 'catalog';
        view.querySelector('.diagnosticsPublicLabel').hidden = scope !== 'catalog';
        view.querySelector('#diagnosticsPublicHint').hidden = scope !== 'catalog';
        var help = {
            artwork: localizedText('diagnostics.artworkHelp', 'Helps identify which artwork upload or update steps completed or failed and how many images were validated. Images, local paths, private labels and raw errors are not recorded.'),
            playback: localizedText('diagnostics.playbackHelp', 'Helps identify why a station does not play by recording connection and playback steps, their duration and a general audio format. Audio, stream URLs, credentials, private labels and raw errors are not recorded.'),
            dashboard: localizedText('diagnostics.dashboardHelp', 'Helps identify why dashboard actions do not work by recording their outcome and duration. Browser logs, entered text, private labels and raw errors are not recorded.')
        };
        view.querySelector('.diagnosticsRecordingHelp').textContent = help[scope] || '';
        var startLabels = {
            artwork: localizedText('diagnostics.startArtwork', 'Start artwork recording'),
            playback: localizedText('diagnostics.startPlayback', 'Start playback recording'),
            dashboard: localizedText('diagnostics.startDashboard', 'Start dashboard recording')
        };
        view.querySelector('.diagnosticsStart').textContent = startLabels[scope] || localizedText('diagnostics.start', 'Start recording');
        var status = {
            recording: localizedText('diagnostics.recording', 'Recording is in progress.'),
            stopped: localizedText('diagnostics.stopped', 'Recording stopped. Capture a pack to review it.'),
            interrupted: localizedText('diagnostics.interrupted', 'Recording was interrupted. Capture a pack to review the available events.'),
            limit: localizedText('diagnostics.limit', 'Recording stopped after reaching a limit. Capture a pack to review the available events.'),
            clock_error: localizedText('diagnostics.clockError', 'This recording is dated in the future. Check the server clock before capturing it.')
        };
        view.querySelector('.diagnosticsRecordingStatus').textContent = (state.recordingStorageUnavailable
            ? localizedText("inline.87e005f726d00cd0ba29", state.recordingError || 'Private diagnostic storage is unavailable.')
            : state.recordingError ? localizedText('diagnostics.recordingWriteFailed', 'Some diagnostic events could not be recorded. Available events may still be captured.') : '') ||
            (recording && status[recording.State]) || localizedText('diagnostics.notRecording', 'No recording is available for this scope.');
        view.querySelector('.diagnosticsPacks').disabled = !!state.busy || !state.packs.length;
        view.querySelector('.diagnosticsDownload').disabled = !!state.busy || !pack;
        view.querySelector('.diagnosticsDelete').disabled = !!state.busy || !pack;
        view.querySelector('.diagnosticsDeleteAll').disabled = !!state.busy || !state.hasStoredPacks;
        view.querySelector('.diagnosticsReviewed').disabled = !!state.busy || !reporting;
        view.querySelector('.diagnosticsOpen').disabled = !!state.busy || !reporting ||
            !view.querySelector('.diagnosticsReviewed').checked;
    }

    function diagnosticsClearPreview(instance) {
        var view = instance.view, state = instance.diagnostics;
        state.preview = null;
        state.previewVersion++;
        diagnosticsResetReview(instance);
        view.querySelector('.diagnosticsPreview').textContent = '';
        view.querySelector('.diagnosticsDraftTitle').textContent = '';
        view.querySelector('.diagnosticsDraftBody').textContent = '';
        view.querySelector('.diagnosticsPreviewDetails').hidden = true;
        view.querySelector('.diagnosticsDraftDetails').hidden = true;
        diagnosticsControls(instance);
    }

    function diagnosticsShowPreview(instance, pack) {
        var view = instance.view, state = instance.diagnostics;
        diagnosticsResetReview(instance);
        state.preview = pack;
        view.querySelector('.diagnosticsPreview').textContent = pack.PreviewText;
        view.querySelector('.diagnosticsDraftTitle').textContent = pack.DraftTitle || '';
        view.querySelector('.diagnosticsDraftBody').textContent = pack.DraftBody || '';
        view.querySelector('.diagnosticsPreviewDetails').hidden = false;
        view.querySelector('.diagnosticsDraftDetails').hidden = false;
        view.querySelector('.diagnosticsRepository').textContent = pack.Repository || state.repository || 'Unavailable';
        view.querySelector('.diagnosticsPackHint').textContent = pack.PublicNavigationIncluded
            ? localizedText("inline.1c70657ff78a907a9805", 'This pack includes public navigation details.') : localizedText("inline.7f817c03205b8e37d24e", 'This pack excludes public navigation details.');
        if (pack.ReportingError || state.reportingError)
            diagnosticsMessage(instance, localizedText("inline.326dc93c64fab255a7fc", 'Reporting requires a valid GitHub owner/repo in DiagnosticsIssueRepository. Choose and save a destination above; local capture and download remain available.'), true);
        diagnosticsControls(instance);
    }

    function diagnosticsApplyList(instance, result) {
        var state = instance.diagnostics, view = instance.view, select = view.querySelector('.diagnosticsPacks');
        var oldRepository = state.repository;
        var oldStorageError = state.storageError;
        state.repository = result.Repository || null;
        state.reportingError = result.ReportingError || null;
        state.storageError = result.StorageError || null;
        state.latest = result.LatestRefresh || null;
        state.captureAvailable = result.CaptureAvailable === true;
        state.recordings = Array.isArray(result.Recordings) ? result.Recordings : [];
        state.recordingError = result.RecordingError || null;
        state.recordingStorageUnavailable = result.RecordingStorageUnavailable === true;
        state.packs = Array.isArray(result.Packs) ? result.Packs : [];
        state.hasStoredPacks = result.HasStoredPacks === true || !!state.packs.length;
        var unreadable = typeof result.UnreadablePacks === 'number' && result.UnreadablePacks > 0 ? result.UnreadablePacks : 0;
        var futureDated = typeof result.FutureDatedPacks === 'number' && result.FutureDatedPacks > 0 ? result.FutureDatedPacks : 0;
        var warning = view.querySelector('.diagnosticsPackWarning');
        var warnings = [];
        if (unreadable) warnings.push(formatMessage('unreadablePacks', { count: formattedNumber(unreadable) }, unreadable));
        if (futureDated) warnings.push(formatMessage('futureDatedPacks', { count: formattedNumber(futureDated) }, futureDated));
        warning.textContent = warnings.join(' ');
        warning.hidden = !warnings.length;
        diagnosticsSyncSavedRepository(instance, result);
        if (oldRepository !== state.repository) diagnosticsResetReview(instance);
        var latest = state.latest;
        view.querySelector('.diagnosticsLatest').textContent = latest
            ? formatMessage('diagnosticLatest', { details: [latest.Category, statusLabel(latest.State),
                latest.StartedUtc && localDate(latest.StartedUtc)].filter(Boolean).join(' - ') }) +
                (latest.Busy ? messages.activeSnapshot : '')
            : localizedText("inline.cb07bccc6e204e8e171b", 'No refresh is available to capture.');
        var selected = state.preview ? state.preview.Id : select.value;
        var matching = state.packs.find(function (item) { return item.Id === selected; });
        if (state.preview && (!matching || matching.Revision !== state.preview.Revision ||
            (state.preview.Repository || null) !== state.repository)) {
            diagnosticsClearPreview(instance);
            selected = null;
        }
        if (!matching) selected = null;
        select.textContent = '';
        var placeholder = document.createElement('option');
        placeholder.value = '';
        placeholder.textContent = state.packs.length ? localizedText("inline.7d8585aa6d1c5b44c3df", 'Select a saved pack') : localizedText("inline.6d6cc7ae99b12cb77dbb", 'No saved diagnostic packs');
        select.appendChild(placeholder);
        state.packs.forEach(function (item) {
            var option = document.createElement('option');
            option.value = item.Id;
            option.textContent = [item.CapturedUtc && localDate(item.CapturedUtc), item.Category, statusLabel(item.State),
                formatMessage('diagnosticBytes', { count: formattedNumber(item.Bytes) }, item.Bytes)].filter(Boolean).join(' - ');
            select.appendChild(option);
        });
        select.value = selected || '';
        view.querySelector('.diagnosticsRepository').textContent = state.repository || 'Unavailable';
        if (state.storageError)
            diagnosticsMessage(instance, result.StorageErrorCode === 'StorageUnavailable'
                ? localizedText("inline.87e005f726d00cd0ba29", state.storageError)
                : result.StorageErrorCode ? state.storageError : serverMessageText(state.storageError), true);
        else if (state.reportingError)
            diagnosticsMessage(instance, localizedText("inline.326dc93c64fab255a7fc", 'Reporting requires a valid GitHub owner/repo in DiagnosticsIssueRepository. Choose and save a destination above; local capture and download remain available.'), true);
        else if (oldStorageError) diagnosticsMessage(instance, '');
        diagnosticsControls(instance);
    }

    function diagnosticsLoad(instance) {
        var state = instance.diagnostics;
        if (!diagnosticsCurrent(instance, state)) return;
        if (state.listPending || state.busy) { state.listAgain = true; return; }
        state.listPending = true;
        var version = state.listVersion;
        return diagnosticsRequest('').then(function (result) {
            if (!diagnosticsCurrent(instance, state) || version !== state.listVersion) return;
            diagnosticsApplyList(instance, result);
        }).catch(function () {
            if (diagnosticsCurrent(instance, state) && version === state.listVersion)
                diagnosticsMessage(instance, localizedText("inline.141fd7d6aab70b5d0246", 'Shareable diagnostics are unavailable. Check administrator access and try reopening the page.'), true);
        }).finally(function () {
            if (!diagnosticsCurrent(instance, state)) return;
            state.listPending = false;
            if (state.listAgain) { state.listAgain = false; diagnosticsLoad(instance); }
        });
    }

    function diagnosticsSelect(instance) {
        var state = instance.diagnostics, id = instance.view.querySelector('.diagnosticsPacks').value;
        diagnosticsClearPreview(instance);
        var version = state.previewVersion;
        diagnosticsMessage(instance, '');
        if (!id) return;
        return diagnosticsRequest('/Pack', null, { Id: id }).then(function (pack) {
            if (!diagnosticsCurrent(instance, state) || version !== state.previewVersion ||
                instance.view.querySelector('.diagnosticsPacks').value !== id) return;
            var item = state.packs.find(function (entry) { return entry.Id === id; });
            if (!item || pack.Id !== id || pack.Revision !== item.Revision || (pack.Repository || null) !== state.repository) {
                diagnosticsMessage(instance, localizedText("inline.5900cf9fbaa5c448c46b", 'The pack or reporting destination changed. Refresh the list and review again.'), true);
                diagnosticsLoad(instance);
                return;
            }
            diagnosticsShowPreview(instance, pack);
        }).catch(function () {
            if (diagnosticsCurrent(instance, state) && version === state.previewVersion)
                diagnosticsMessage(instance, localizedText("inline.087ba4a8685e6fb4aa64", 'Could not load the diagnostic pack. Select it again to retry.'), true);
        });
    }

    function diagnosticsCapture(instance) {
        var state = instance.diagnostics;
        var scope = instance.view.querySelector('#diagnosticsScope').value;
        if (!diagnosticsCurrent(instance, state) || instance.view.querySelector('.diagnosticsCapture').disabled) return;
        state.busy = true;
        state.listVersion++;
        diagnosticsControls(instance);
        diagnosticsMessage(instance, localizedText("inline.db5cfe8e5edca8997906", 'Capturing a redacted snapshot...'));
        var data = scope === 'catalog'
            ? { RunId: state.latest.RunId, IncludePublicNavigation: instance.view.querySelector('.diagnosticsPublic').checked }
            : { Scope: scope };
        return diagnosticsRequest(scope === 'catalog' ? '/Capture' : '/Recording/Capture', data).then(function (pack) {
            if (!diagnosticsCurrent(instance, state)) return;
            state.packs = state.packs.filter(function (item) { return item.Id !== pack.Id; });
            state.packs.unshift(pack);
            state.hasStoredPacks = true;
            diagnosticsShowPreview(instance, pack);
            diagnosticsMessage(instance, pack.ReportingError || state.reportingError
                ? localizedText("inline.4e6a07523e527ca41160", 'Redacted pack saved locally. Configure an approved DiagnosticsIssueRepository to enable reporting; download remains available.')
                : localizedText("inline.7c1be79e9c10d496cbd4", 'Redacted pack saved locally. Review it before sharing.'), !!(pack.ReportingError || state.reportingError));
        }).catch(function () {
            if (diagnosticsCurrent(instance, state))
                diagnosticsMessage(instance, localizedText("inline.34a4d4b6aa7db9143bbe", 'Could not capture the diagnostic pack. Check the latest refresh and server storage before trying again.'), true);
        }).finally(function () {
            if (!diagnosticsCurrent(instance, state)) return;
            state.busy = false;
            diagnosticsControls(instance);
            diagnosticsLoad(instance);
        });
    }

    function diagnosticsRecordingAction(instance, action) {
        var state = instance.diagnostics, scope = instance.view.querySelector('#diagnosticsScope').value;
        if (!diagnosticsCurrent(instance, state) || state.busy || scope === 'catalog') return;
        state.busy = true;
        state.listVersion++;
        diagnosticsControls(instance);
        return (instance.diagnosticEventTail || Promise.resolve()).then(function () {
            return diagnosticsRequest('/Recording', { Scope: scope, Action: action });
        }).then(function (recordings) {
            if (diagnosticsCurrent(instance, state)) state.recordings = recordings;
        }).catch(function () {
            if (diagnosticsCurrent(instance, state))
                diagnosticsMessage(instance, localizedText('diagnostics.recordingFailed', 'The recording action failed. Check administrator access and private diagnostic storage.'), true);
        }).finally(function () {
            if (!diagnosticsCurrent(instance, state)) return;
            state.busy = false;
            diagnosticsControls(instance);
            diagnosticsLoad(instance);
        });
    }

    function diagnosticsDashboardEvent(instance, stage, outcome, started) {
        var state = instance.diagnostics;
        if (!state || !(state.recordings || []).some(function (item) { return item.Scope === 'dashboard' && item.State === 'recording'; })) return;
        instance.diagnosticEventTail = (instance.diagnosticEventTail || Promise.resolve()).then(function () {
            return diagnosticsRequest('/Recording/Event', {
                Stage: stage, Outcome: outcome, ElapsedMilliseconds: Math.min(3600000, Math.max(0, Date.now() - started))
            }).then(function (result) {
                if (!result || !result.Accepted) throw new Error('Diagnostic event was not accepted.');
            });
        }).catch(function () {
            if (diagnosticsCurrent(instance, state))
                diagnosticsMessage(instance, localizedText('diagnostics.eventsFailed', 'Some dashboard diagnostic events could not be recorded.'), true);
        });
    }

    function diagnosticsValidUrl(url, repository, pack) {
        try {
            if (!/^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/.test(repository)) return false;
            var parsed = new URL(url);
            return parsed.protocol === 'https:' && parsed.hostname === 'github.com' && !parsed.port &&
                !parsed.username && !parsed.password && !parsed.hash &&
                parsed.pathname === '/' + repository + '/issues/new' &&
                Array.from(parsed.searchParams.keys()).length === 2 &&
                parsed.searchParams.get('title') === pack.DraftTitle &&
                parsed.searchParams.get('body') === pack.DraftBody;
        } catch (error) { return false; }
    }

    function diagnosticsDraft(instance) {
        var state = instance.diagnostics, view = instance.view, pack = state.preview;
        if (!diagnosticsCurrent(instance, state) || view.querySelector('.diagnosticsOpen').disabled ||
            !view.querySelector('.diagnosticsReviewed').checked || !pack) return;
        var review = state.reviewVersion, version = state.previewVersion;
        diagnosticsClearDraftLink(instance);
        state.busy = true;
        diagnosticsControls(instance);
        diagnosticsMessage(instance, localizedText("inline.0fd933117cacf66a5642", 'Validating the reviewed pack and GitHub destination...'));
        return diagnosticsRequest('/Draft', { Id: pack.Id, Revision: pack.Revision, Repository: pack.Repository })
            .then(function (result) {
                if (!diagnosticsCurrent(instance, state) || state.preview !== pack ||
                    state.reviewVersion !== review || state.previewVersion !== version ||
                    !view.querySelector('.diagnosticsReviewed').checked) return;
                if (result.Id !== pack.Id || result.Revision !== pack.Revision ||
                    result.Repository !== pack.Repository || result.Repository !== state.repository ||
                    result.Url !== pack.DraftUrl || !diagnosticsValidUrl(result.Url, result.Repository, pack)) {
                    diagnosticsResetReview(instance);
                    diagnosticsMessage(instance, localizedText("inline.1128e868b34b5786c02a", 'The pack or reporting destination changed. Select the pack and review the draft again.'), true);
                    diagnosticsLoad(instance);
                    return;
                }
                var link = view.querySelector('.diagnosticsDraftLink');
                link.href = result.Url;
                link.hidden = false;
                diagnosticsMessage(instance, localizedText("inline.a05090dee1250809d255", 'Draft validated. If no tab opens, use the GitHub draft link below. Attach the downloaded JSON pack and submit it on GitHub; no issue has been created or pack uploaded by this page.'));
                try {
                    // Opening a placeholder tab first can pause Emby and invalidate the pending validation.
                    window.open(result.Url, '_blank', 'noopener,noreferrer');
                } catch (error) {
                    diagnosticsMessage(instance, localizedText("inline.a3ade8ba80432df917ef", 'The browser could not open a new tab. Use the reviewed GitHub draft link below, then attach the downloaded JSON pack and submit the issue yourself.'), true);
                }
            }).catch(function () {
                if (diagnosticsCurrent(instance, state)) {
                    diagnosticsResetReview(instance);
                    diagnosticsMessage(instance, localizedText("inline.32297411e458f1197a6e", 'Could not open the draft. The pack or repository may have changed; select and review it again.'), true);
                }
            }).finally(function () {
                if (!diagnosticsCurrent(instance, state)) return;
                state.busy = false;
                diagnosticsControls(instance);
                if (state.listAgain) { state.listAgain = false; diagnosticsLoad(instance); }
            });
    }

    function diagnosticsDelete(instance, all) {
        var state = instance.diagnostics, view = instance.view, pack = state.preview;
        if (state.busy || (!all && !pack) || (all && !state.hasStoredPacks)) return;
        state.deleteTarget = all ? { All: true } : { Id: pack.Id, Revision: pack.Revision };
        state.deleteFocus = view.querySelector(all ? '.diagnosticsDeleteAll' : '.diagnosticsDelete');
        view.querySelector('.diagnosticsDeleteTitle').textContent = all ? localizedText("inline.082aaf26ad5b63fb28f2", 'Delete all saved diagnostic packs?') : localizedText("inline.306c982324aae5884dc3", 'Delete saved diagnostic pack?');
        view.querySelector('.diagnosticsDeleteConfirm').textContent = all ? localizedText("inline.f0609ff01bf0e8f886cd", 'Delete all packs') : localizedText("inline.7dc35957c6e74ed0834c", 'Delete pack');
        view.querySelector('.diagnosticsDeleteDialog').showModal();
        view.querySelector('.diagnosticsDeleteCancel').focus();
    }

    function diagnosticsDeleteAllRecordings(instance) {
        var state = instance.diagnostics, view = instance.view;
        if (state.busy || view.querySelector('.diagnosticsDeleteAllRecordings').disabled) return;
        state.deleteTarget = { Action: 'delete_all' };
        state.deleteFocus = view.querySelector('.diagnosticsDeleteAllRecordings');
        view.querySelector('.diagnosticsDeleteTitle').textContent = localizedText('diagnostics.confirmDeleteAllRecordings', 'Stop and delete all recordings? Saved packs will not be deleted.');
        view.querySelector('.diagnosticsDeleteConfirm').textContent = localizedText('diagnostics.deleteAllRecordings', 'Delete all recordings');
        view.querySelector('.diagnosticsDeleteDialog').showModal();
        view.querySelector('.diagnosticsDeleteCancel').focus();
    }

    function diagnosticsConfirmDelete(instance) {
        var state = instance.diagnostics, view = instance.view, target = state.deleteTarget;
        if (!diagnosticsCurrent(instance, state) || state.busy || !target) return;
        state.deleteTarget = null;
        view.querySelector('.diagnosticsDeleteDialog').close();
        state.busy = true;
        state.listVersion++;
        diagnosticsControls(instance);
        var deleteRecordings = target.Action === 'delete_all';
        var deletion = deleteRecordings ? (instance.diagnosticEventTail || Promise.resolve()).then(function () {
            return diagnosticsRequest('/Recording', target);
        }) : diagnosticsRequest('/Delete', target);
        return deletion.then(function (result) {
            if (!diagnosticsCurrent(instance, state)) return;
            if (deleteRecordings) {
                state.recordings = result;
                state.recordingError = null;
                state.recordingStorageUnavailable = false;
                diagnosticsLoad(instance);
            } else diagnosticsApplyList(instance, result);
            if (!state.storageError && !state.reportingError)
                diagnosticsMessage(instance, deleteRecordings
                    ? localizedText('diagnostics.recordingsDeleted', 'Local recordings deleted. Saved packs were not changed.')
                    : localizedText("inline.3ce76be8a1a070e21cbf", 'Local diagnostic pack deletion completed.'));
            view.querySelector('.diagnosticsCapture').focus();
        }).catch(function () {
            if (diagnosticsCurrent(instance, state))
                diagnosticsMessage(instance, deleteRecordings
                    ? localizedText('diagnostics.recordingFailed', 'The recording action failed. Check administrator access and private diagnostic storage.')
                    : localizedText("inline.fc365cffbdca6030dab5", 'Could not delete the diagnostic pack. Check the saved packs before trying again.'), true);
        }).finally(function () {
            if (!diagnosticsCurrent(instance, state)) return;
            state.busy = false;
            diagnosticsControls(instance);
            if (state.listAgain) { state.listAgain = false; diagnosticsLoad(instance); }
        });
    }

    function message(instance, text, configurationRequired, isError) {
        var status = instance.view.querySelector('.settingsMessage');
        feedbackMessage(status, text, isError !== false);
        status.setAttribute('data-configuration-required', String(!!configurationRequired));
    }

    function clearSettingError(instance) {
        var field = instance.invalidSettingField;
        if (!field) return;
        field.removeAttribute('aria-invalid');
        field.removeAttribute('aria-errormessage');
        instance.invalidSettingField = null;
        instance.view.querySelector('#tuneInSettingFieldError').textContent = '';
    }

    function focusSetting(instance, field) {
        for (var parent = field.parentElement; parent && parent !== instance.view; parent = parent.parentElement) {
            if (parent.tagName === 'DETAILS') parent.open = true;
        }
        field.focus();
    }

    function settingError(instance, selector, description) {
        clearSettingError(instance);
        var field = instance.view.querySelector(selector);
        instance.invalidSettingField = field;
        message(instance, description);
        instance.view.querySelector('#tuneInSettingFieldError').textContent = description;
        field.setAttribute('aria-invalid', 'true');
        field.setAttribute('aria-errormessage', 'tuneInSettingFieldError');
        focusSetting(instance, field);
    }

    function button(text, action) {
        var element = document.createElement('button');
        element.type = 'button';
        element.setAttribute('is', 'emby-button');
        element.textContent = displayText(text);
        element.className = 'raised button-submit emby-button';
        element.addEventListener('click', action);
        return element;
    }

    function bindDisclosure(summary, onToggle) {
        summary.addEventListener('click', function (event) {
            event.preventDefault();
            if (onToggle) onToggle();
            summary.parentNode.open = !summary.parentNode.open;
        });
    }

    function checkbox(text, checked, action) {
        var label = document.createElement('label');
        label.className = 'emby-checkbox-label';
        var input = document.createElement('input');
        input.type = 'checkbox';
        input.setAttribute('is', 'emby-checkbox');
        input.checked = checked;
        if (action) input.addEventListener('change', action);
        var caption = document.createElement('span');
        caption.textContent = text;
        label.appendChild(input);
        label.appendChild(caption);
        return { label: label, input: input };
    }

    function configurationRequired(config) {
        return config.SchemaVersion !== 1 || !config.ConfigurationCompleted;
    }

    function browsingStatus(config) {
        if (configurationRequired(config))
            return messages.browsingNotConfigured;
        return '';
    }

    function renderCatalogRefreshPrompt(instance) {
        var element = instance.view.querySelector('.catalogRefreshPrompt');
        var status = instance.refreshStatus;
        var configured = instance.config && instance.config.SchemaVersion === 1 && instance.config.ConfigurationCompleted;
        var visible = !!configured && !!status && status.State === 'NeverRun'
            && status.HasRefreshBeenStarted === false && !status.StartedUtc;
        element.hidden = !visible;
        element.textContent = visible
            ? localizedText("inline.449c10b0d3d3328034aa", 'Please go to the Catalog Refresh section to refresh your library\'s TuneIn catalog')
            : '';
    }

    function selectorStatus(error) {
        if (!error) return undefined;
        var code = error.status;
        if (code == null) code = error.statusCode;
        if (code == null && error.response) code = error.response.status;
        return (typeof code === 'number' || typeof code === 'string' && /^\d{3}$/.test(code))
            ? Number(code) : undefined;
    }

    function createSelector(instance, spec, openByDefault) {
        var epoch = instance.viewEpoch;
        var section = document.createElement('details');
        var heading = document.createElement('summary');
        heading.textContent = displayText(spec[2]);
        section.appendChild(heading);
        section.className = 'tuneInSection tuneInSelectorCategory';
        heading.className = 'tuneInSectionLabel';
        section.open = openByDefault && !spec[3];
        var picker = document.createElement('div');
        picker.className = 'tuneInSelectorPicker';
        var columns = document.createElement('div');
        columns.className = 'tuneInSelectorColumns';
        columns.setAttribute('data-mode', spec[3] ? selectorMode(instance, spec) : 'selected');
        var savedColumn = document.createElement('div');
        savedColumn.className = 'tuneInSelectorSavedColumn';
        var savedHeading = document.createElement('h3');
        savedHeading.textContent = localizedText("inline.977eb564f4be82d9f1ad", 'Saved choices');
        savedColumn.appendChild(savedHeading);
        var savedActions = document.createElement('div');
        savedActions.className = 'tuneInSelectorSavedActions';
        var choicesToRemove = new Set();
        var deleteChoices = button('Select Items for Delete', function () {
            if (epoch !== instance.viewEpoch || !choicesToRemove.size ||
                !browsingSelected(instance) || editingBlocked(instance) || deleteDialog.open) return;
            deleteDescription.textContent = formatMessage('deleteChoices',
                { count: formattedNumber(choicesToRemove.size), category: displayText(spec[2]) }, choicesToRemove.size);
            deleteDialog.showModal();
        });
        deleteChoices.className += ' tuneInSelectorDeleteTrigger';
        deleteChoices.disabled = true;
        savedActions.appendChild(deleteChoices);
        savedColumn.appendChild(savedActions);
        var saved = document.createElement('div');
        saved.className = 'tuneInSelectorSaved';
        savedColumn.appendChild(saved);
        var savedStatus = document.createElement('p');
        savedStatus.setAttribute('role', 'status');
        savedColumn.appendChild(savedStatus);
        var deleteDialog = document.createElement('dialog');
        deleteDialog.className = 'tuneInRecoveryDialog tuneInSelectorDeleteDialog';
        var deleteTitle = document.createElement('h3');
        deleteTitle.id = 'tuneInSelectorDeleteTitle-' + spec[0];
        deleteTitle.textContent = localizedText("inline.9c4a6161e2a1401eb13c", 'Delete selected choices?');
        deleteDialog.setAttribute('aria-labelledby', deleteTitle.id);
        var deleteDescription = document.createElement('p');
        deleteDescription.id = 'tuneInSelectorDeleteDescription-' + spec[0];
        deleteDialog.setAttribute('aria-describedby', deleteDescription.id);
        var deleteActions = document.createElement('div');
        deleteActions.className = 'tuneInRecoveryActions';
        var confirmDeletion = button('Delete Selected Items', function () {
            if (epoch !== instance.viewEpoch || !deleteDialog.open || !choicesToRemove.size ||
                !browsingSelected(instance) || editingBlocked(instance)) return;
            var removing = choicesToRemove;
            instance.config[spec[1]] = (instance.config[spec[1]] || []).filter(function (choice) {
                return !removing.has(choice);
            });
            choicesToRemove.clear();
            instance.selectionDeletionPending = true;
            deleteDialog.close();
            renderSaved();
            setupChanged(instance);
        });
        confirmDeletion.className += ' tuneInSelectorConfirmDeletion';
        var cancelDeletion = button('Cancel', function () {
            if (epoch === instance.viewEpoch) deleteDialog.close();
        });
        deleteActions.appendChild(confirmDeletion);
        deleteActions.appendChild(cancelDeletion);
        deleteDialog.appendChild(deleteTitle);
        deleteDialog.appendChild(deleteDescription);
        deleteDialog.appendChild(deleteActions);
        savedColumn.appendChild(deleteDialog);
        var topicNames = new Map();
        var savedLabels = new Map();
        var requests = new Map();
        var selectorLocale = currentLocale();
        function requestChoices(parent) {
            if (!requests.has(parent)) requests.set(parent, ApiClient.ajax({
                type: 'GET', dataType: 'json',
                url: ApiClient.getUrl('TuneIn/Selectors', { Category: spec[0], Parent: parent, Locale: selectorLocale })
            }).then(function (data) {
                if (!data || !Array.isArray(data.Items)) throw new Error('Invalid selector response.');
                return data;
            }).catch(function (error) {
                requests.delete(parent);
                throw error;
            }));
            return requests.get(parent);
        }
        function rememberLabel(item) {
            if (item && item.Id && (item.Path || item.Name))
                savedLabels.set(item.Id, item.Path || item.Name);
        }
        function hydrateSavedLabels() {
            if (!spec[4] || /^en(?:-|$)/i.test(selectorLocale)) return;
            var choices = (instance.config[spec[1]] || []).slice();
            function unavailable() {
                if (epoch === instance.viewEpoch && currentLocale() === selectorLocale)
                    feedbackMessage(savedStatus, messages.savedLabelsUnavailable, true);
            }
            var sequence = Promise.resolve();
            choices.forEach(function (choice) {
                sequence = sequence.then(function () {
                    if (epoch !== instance.viewEpoch || currentLocale() !== selectorLocale) return;
                    var ancestors = Array.isArray(choice.AncestorIds) ? choice.AncestorIds.slice(1) : [];
                    if (ancestors.length > 20) throw new Error('Saved selector ancestry exceeds the limit.');
                    var parent = '';
                    return ancestors.reduce(function (chain, ancestor) {
                        return chain.then(function () {
                            if (epoch !== instance.viewEpoch || currentLocale() !== selectorLocale) return false;
                            return requestChoices(parent).then(function (data) {
                                if (data.Warning) unavailable();
                                var match = data.Items.find(function (item) { return item.Id === ancestor && item.CanExpand; });
                                if (!match) throw new Error('Saved selector ancestry is unavailable.');
                                parent = ancestor;
                                return true;
                            });
                        }).then(function (current) {
                            if (current === false) throw new Error('Selector view changed.');
                        });
                    }, Promise.resolve()).then(function () {
                        if (epoch !== instance.viewEpoch || currentLocale() !== selectorLocale) return;
                        return requestChoices(parent).then(function (data) {
                            if (epoch !== instance.viewEpoch || currentLocale() !== selectorLocale) return;
                            if (data.Warning) unavailable();
                            var item = data.Items.find(function (entry) { return entry.Id === choice.Id; });
                            if (!item) throw new Error('Saved selector choice is unavailable.');
                            rememberLabel(item);
                            renderSaved();
                        });
                    });
                }).catch(function (error) {
                    if (epoch !== instance.viewEpoch || currentLocale() !== selectorLocale) return;
                    unavailable();
                    console.error('Unable to translate a saved TuneIn selector choice.', error);
                });
            });
        }
        var openRoot;
        function showChoices() {
            if (section.open && !picker.hidden && openRoot && !instance.saving && !instance.refreshBusy)
                return openRoot();
        }
        heading.addEventListener('click', function (event) {
            event.preventDefault();
            section.open = !section.open;
            if (section.open) return showChoices();
            root.open = false;
        });
        if (spec[3]) {
            var modeControl = document.createElement('select');
            modeControl.setAttribute('is', 'emby-select');
            modeControl.setAttribute('aria-label', formatMessage('selectorCoverage', { category: displayText(spec[2]) }));
            modeControl.className = 'tuneInSelectorMode';
            (spec[0] === 'local' ? [['selected', 'Selected only']]
                : [['all', 'All'], ['selected', 'Selected only']]).forEach(function (choice) {
                var option = document.createElement('option');
                option.value = choice[0];
                option.textContent = displayText(choice[1]);
                modeControl.appendChild(option);
            });
            modeControl.value = selectorMode(instance, spec);
            var hint = document.createElement('p');
            hint.className = 'fieldDescription';
            hint.textContent = localizedText("inline.b7e2a925c74421d53333", 'Choose at least one option offered by TuneIn. If a saved choice is no longer available, review your selections before refreshing.');
            section.appendChild(modeControl);
            picker.appendChild(hint);
            modeControl.addEventListener('change', function () {
                if (epoch !== instance.viewEpoch || !browsingSelected(instance) || editingBlocked(instance)) {
                    modeControl.value = selectorMode(instance, spec);
                    return;
                }
                instance.config[spec[3]] = modeControl.value;
                picker.hidden = modeControl.value !== 'selected';
                columns.setAttribute('data-mode', modeControl.value);
                setupChanged(instance);
                if (!picker.hidden) return showChoices();
                root.open = false;
            });
            picker.hidden = modeControl.value !== 'selected';
        }
        function savedCaption(choice) {
            return spec[4] ? savedLabels.get(choice.Id) || choice.Path || choice.Name || choice.Id : topicNames.get(choice) || choice;
        }
        function updateDeleteButton() {
            var selectedCount = choicesToRemove.size;
            deleteChoices.textContent = selectedCount ? localizedText("inline.88176c1ea4f4fd7e3581", 'Delete Selected Items') : localizedText("inline.8e0e3b18d8f42f0834ad", 'Select Items for Delete');
            deleteChoices.disabled = !selectedCount;
            deleteChoices.setAttribute('aria-label', selectedCount
                ? formatMessage('selectorDelete', { category: displayText(spec[2]) })
                : formatMessage('selectorChooseDelete', { category: displayText(spec[2]) }));
        }
        function renderSaved() {
            saved.textContent = '';
            var choices = instance.config[spec[1]] || [];
            choicesToRemove.forEach(function (choice) {
                if (!choices.includes(choice)) choicesToRemove.delete(choice);
            });
            updateDeleteButton();
            if (!choices.length) {
                var empty = document.createElement('p');
                empty.textContent = localizedText("inline.d8cbaeae38a683b19a6b", 'No choices saved.');
                saved.appendChild(empty);
                $(savedColumn).trigger('create');
                return;
            }
            choices.forEach(function (choice) {
                var row = document.createElement('div');
                row.className = 'tuneInSelectorSavedChoice';
                var text = savedCaption(choice);
                var control = checkbox(text, choicesToRemove.has(choice), function () {
                    if (epoch !== instance.viewEpoch || !browsingSelected(instance) || editingBlocked(instance)) return;
                    if (control.input.checked) choicesToRemove.add(choice);
                    else choicesToRemove.delete(choice);
                    updateDeleteButton();
                });
                control.input.setAttribute('aria-label', formatMessage('selectForDeletion', { choice: text }));
                control.label.className += ' tuneInSelectorRemovalChoice';
                row.appendChild(control.label);
                saved.appendChild(row);
            });
            $(savedColumn).trigger('create');
        }
        function add(item, feedback) {
            if (epoch !== instance.viewEpoch || !browsingSelected(instance) || editingBlocked(instance)) return;
            var list = instance.config[spec[1]] || [];
            if (spec[4]) rememberLabel(item);
            if (spec[3]) {
                if (selectorMode(instance, spec) !== 'selected') return;
                if (spec[4]) {
                    var existing = list.find(function (entry) { return entry && entry.Id === item.Id; });
                    if (existing) existing.Enabled = true;
                    else {
                        if (list.length >= 100) {
                            feedbackMessage(feedback, localizedText("inline.2a174c8473db4281d09d", 'Remove a saved choice before adding another (limit: 100).'), true);
                            return;
                        }
                        list.push({ Id: item.Id, Name: item.CanonicalName || item.Name, Path: item.CanonicalPath || item.Path,
                            AncestorIds: item.AncestorIds, Enabled: true });
                    }
                    instance.config[spec[1]] = list;
                } else if (!list.includes(item.Id)) {
                    if (list.length >= 100) {
                        feedbackMessage(feedback, localizedText("inline.2a174c8473db4281d09d", 'Remove a saved choice before adding another (limit: 100).'), true);
                        return;
                    }
                    instance.config[spec[1]] = list.concat(item.Id);
                }
                renderSaved();
                setupChanged(instance);
                feedbackMessage(feedback, formatMessage('selected', { choice: item.Path || item.Name || item.Id }));
                return;
            }
            var existing = list.find(function (entry) { return entry.Id === item.Id; });
            if (existing) existing.Enabled = true;
            else {
                if (list.length >= 100) {
                    feedbackMessage(feedback, localizedText("inline.2a174c8473db4281d09d", 'Remove a saved choice before adding another (limit: 100).'), true);
                    return;
                }
                list.push({ Id: item.Id, Name: item.CanonicalName || item.Name, Path: item.CanonicalPath || item.Path, AncestorIds: item.AncestorIds, Enabled: true });
                instance.config[spec[1]] = list;
            }
            renderSaved();
            setupChanged(instance);
            feedbackMessage(feedback, formatMessage('selected', { choice: item.Path }));
        }

        function branch(parent, caption) {
            var details = document.createElement('details');
            var summary = document.createElement('summary');
            summary.textContent = caption;
            details.appendChild(summary);
            var content = document.createElement('div');
            content.className = parent ? 'tuneInSelectorBranch' : 'tuneInSelectorWindow';
            if (!parent) {
                content.setAttribute('role', 'region');
                content.setAttribute('aria-label', formatMessage('selectorChoices', { category: displayText(spec[2]) }));
                content.setAttribute('tabindex', '0');
            }
            details.appendChild(content);
            var status = document.createElement('p');
            status.className = 'tuneInSelectorStatus';
            status.setAttribute('role', 'status');
            content.appendChild(status);
            var results = document.createElement('ul');
            results.className = 'tuneInSelectorResults';
            content.appendChild(results);
            var loaded = false;
            var pending;
            function load() {
                if (epoch !== instance.viewEpoch || !browsingSelected(instance) || picker.hidden || loaded) return;
                if (pending) return pending;
                feedbackMessage(status, localizedText("inline.63e1b52a88875156d070", 'Loading choices...'));
                results.textContent = '';
                function fetchChoices() {
                    return requestChoices(parent);
                }
                pending = fetchChoices().catch(function (error) {
                    var code = selectorStatus(error);
                    if ([0, 408, 500, 502, 503, 504].indexOf(code) === -1 ||
                        epoch !== instance.viewEpoch || !browsingSelected(instance) || picker.hidden || !details.open) throw error;
                    feedbackMessage(status, localizedText("inline.0a0397e789b7a84ac8bd", 'Still loading choices. Trying again...'));
                    return new Promise(function (resolve) { setTimeout(resolve, 1000); }).then(function () {
                        if (epoch !== instance.viewEpoch || !browsingSelected(instance) || picker.hidden || !details.open) throw error;
                        return fetchChoices();
                    });
                }).then(function (data) {
                    if (epoch !== instance.viewEpoch) return;
                    loaded = true;
                    var warning = data.Warning === 'Some TuneIn links could not be shown; this branch is incomplete.'
                        ? messages.selectorIncomplete : data.Warning;
                    feedbackMessage(status, warning || (data.Items.length ? '' : localizedText('selector.noFurtherChoices', 'No further choices in this branch.')));
                    data.Items.forEach(function (item) {
                        var row = document.createElement('li');
                        row.className = 'tuneInSelectorRow';
                        var name = item.Name || item.Id;
                        if (!spec[4]) topicNames.set(item.Id, name);
                        if (spec[4]) rememberLabel(item);
                        if (item.CanExpand) row.appendChild(branch(item.Id, name));
                        else {
                            var label = document.createElement('span');
                            label.textContent = name;
                            row.appendChild(label);
                        }
                        if (item.CanSelect) {
                            var select = button('Add', function () { add(item, status); });
                            select.setAttribute('aria-label', formatMessage('addChoice', { choice: item.Path || name }));
                            select.className += ' tuneInSelectorAdd';
                            row.appendChild(select);
                        }
                        results.appendChild(row);
                    });
                    renderSaved();
                    $(content).trigger('create');
                }).catch(function (error) {
                    requests.delete(parent);
                    if (epoch !== instance.viewEpoch) return;
                    console.error('Unable to load TuneIn selector.', error);
                    var code = selectorStatus(error);
                    feedbackMessage(status, code ? formatMessage('selectorLoadHttpError', { code: code })
                        : messages.selectorLoadError, true);
                    var retry = document.createElement('li');
                    retry.appendChild(button('Retry', load));
                    results.appendChild(retry);
                    $(content).trigger('create');
                }).then(function () { pending = null; });
                return pending;
            }
            summary.addEventListener('click', function (event) {
                event.preventDefault();
                if (epoch !== instance.viewEpoch || !browsingSelected(instance) || picker.hidden || instance.saving || instance.refreshBusy) return;
                details.open = !details.open;
                if (details.open) return load();
            });
            details.addEventListener('toggle', function () {
                if (details.open) return load();
            });
            if (!parent) openRoot = function () {
                details.open = true;
                return load();
            };
            return details;
        }
        var root = branch('', formatMessage('browseChoices', { category: displayText(spec[2]) }));
        root.className = 'tuneInSelectorRoot';
        picker.appendChild(root);
        columns.appendChild(picker);
        columns.appendChild(savedColumn);
        section.appendChild(columns);
        var validation = document.createElement('span');
        validation.className = 'fieldDescription tuneInValidationError';
        validation.id = 'tuneInSelectorValidation-' + spec[0];
        validation.setAttribute('role', 'status');
        validation.hidden = true;
        validation.validationControl = modeControl;
        heading.appendChild(validation);
        instance.selectorErrors.set(spec[0], validation);
        renderSaved();
        hydrateSavedLabels();
        return section;
    }

    function editingBlocked(instance) {
        return !instance.config || instance.openingLock || instance.openLockFailed || instance.settingsLocked !== false || instance.lockChanging || instance.saving || instance.optionalSaving ||
            !instance.refreshAvailable || instance.refreshBusy || instance.refreshAction || maintenanceInProgress(instance);
    }

    function maintenanceInProgress(instance) {
        return instance.maintenanceBusy || instance.cleanupBusy || instance.cleanupAction ||
            backupInProgress(instance) || instance.artworkInstalling || instance.artworkApplying;
    }

    function browsingSelected(instance) {
        return instance.view.querySelector('.configurationCompleted').checked;
    }

    function schedulesChanged(instance) {
        if (!instance.savedFilteringConfig) return false;
        var saved = new Map((instance.savedFilteringConfig.RefreshSchedules || []).map(function (schedule) {
            return [schedule.Category, schedule.IntervalHours];
        }));
        return Array.from(new Set(Array.from(saved.keys()).concat(Array.from(instance.refreshSchedules.keys()))))
            .some(function (category) {
                return (saved.get(category) || 0) !== (instance.refreshSchedules.get(category) || 0);
            });
    }

    function renderScheduleChanges(instance) {
        var changed = schedulesChanged(instance);
        instance.view.querySelector('.scheduleChanges').hidden = !changed;
        instance.view.querySelector('.scheduleSaveControls').hidden = !changed;
    }

    function scheduleFeedback(instance, selector, text, error) {
        var element = instance.view.querySelector(selector);
        feedbackMessage(element, text, error);
        element.hidden = !text;
    }

    function setupErrors(instance) {
        var errors = {};
        if (!instance.config || !browsingSelected(instance)) return errors;
        var enabled = function (key) {
            var control = instance.view.querySelector('[data-category="' + key + '"]');
            return !!control && control.checked;
        };
        selectors.forEach(function (spec) {
            var key = { language: 'EnableLanguage', location: 'EnableLocation', music: 'EnableMusic',
                talk: 'EnableTalk', sports: 'EnableSports', podcast: 'EnablePodcasts', local: 'EnableLocalRadio' }[spec[0]];
            if (!enabled(key) || selectorMode(instance, spec) !== 'selected') return;
            if (spec[0] === 'local' && instance.view.querySelector('.localSource').value !== 'regions') return;
            var pattern = spec[0] === 'language' ? /^l[1-9][0-9]{0,9}$/
                : spec[0] === 'local' || spec[0] === 'location' ? /^r[1-9][0-9]{0,9}$/
                : /^[cg][1-9][0-9]{0,9}$/;
            var valid = (instance.config[spec[1]] || []).some(function (choice) {
                return spec[4] ? choice && choice.Enabled !== false && pattern.test(choice.Id)
                    : pattern.test(choice);
            });
            if (!valid) errors[spec[0]] = spec[0] === 'local'
                ? displayText('Add at least one enabled saved city or region for Local Radio, or choose coordinates.')
                : formatMessage('validChoice', { category: displayText(spec[2]) });
        });
        if (enabled('EnableLocalRadio')) {
            var source = instance.view.querySelector('.localSource').value;
            var parts = instance.view.querySelector('.txtLatLon').value.trim().split(',');
            var validCoordinates = parts.length === 2 && parts.every(function (part) {
                return /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(part.trim()) && isFinite(Number(part));
            }) && Math.abs(Number(parts[0])) <= 90 && Math.abs(Number(parts[1])) <= 180;
            if (source !== 'regions' && source !== 'coordinates')
                errors.local = displayText('Choose coordinates or regions for Local Radio.');
            else if (source === 'coordinates' && !validCoordinates)
                errors.local = displayText('Enter finite latitude (-90..90), longitude (-180..180), separated by a comma.');
        }
        if (enabled('EnableFavorites') && !instance.view.querySelector('.txtUsername').value.trim())
            errors.presets = displayText('Enter a TuneIn username for My Favorites.');
        return errors;
    }

    function renderReadiness(instance) {
        if (!instance.config || !instance.setupControlsReady) return;
        var view = instance.view;
        var status = instance.refreshStatus;
        var errors = setupErrors(instance);
        var enabledCount = categories.filter(function (spec) {
            return view.querySelector('[data-category="' + spec[0] + '"]').checked;
        }).length;
        var filtering = browsingSelected(instance);
        var eligible = filtering && enabledCount > Object.keys(errors).length;
        var requirements = filtering && enabledCount > 0 && !Object.keys(errors).length;
        var dirty = instance.setupDirty || schedulesChanged(instance);
        var saved = instance.setupSaved && !dirty &&
            instance.savedFilteringConfig && instance.savedFilteringConfig.SchemaVersion === 1;
        var readyItems = [];
        function item(selector, ready, text) {
            var element = view.querySelector(selector);
            var message = formatMessage(ready ? 'ready' : 'needed', { description: displayText(text) });
            if (element.textContent !== message) element.textContent = message;
            element.setAttribute('data-ready', String(!!ready));
            view.querySelector(selector + 'Check').checked = !!ready;
            readyItems.push(!!ready);
        }
        item('.readinessFiltering', filtering, filtering ? 'Station filtering enabled' : 'Enable TuneIn Station Filtering');
        item('.readinessCategory', eligible, eligible ? 'An eligible category is enabled' : 'Enable an eligible audio category');
        item('.readinessRequirements', requirements, requirements ? 'Category requirements configured' : 'Complete the category requirements below');
        item('.readinessSaved', saved, saved ? 'Settings saved' : 'Save your settings');
        var channel = status && status.ChannelRegistered;
        item('.readinessChannel', channel === true, channel === true ? 'TuneIn channel registered'
            : channel === false ? 'TuneIn channel not registered yet; restart Emby and check plugin registration'
            : 'Waiting to check TuneIn channel registration');
        var baseline = status && status.HasCompleteBaseline === true;
        item('.readinessBaseline', baseline, baseline ? 'First catalog refresh completed'
            : status ? 'Complete the first catalog refresh' : 'Waiting to check the first catalog refresh');
        var setupComplete = instance.setupSaved && instance.savedFilteringConfig &&
            instance.savedFilteringConfig.SchemaVersion === 1 && baseline && channel === true;
        view.querySelector('.tuneInReadiness').hidden = setupComplete || readyItems.every(function (ready) { return ready; });
        view.querySelector('.settingsChangeNotice').hidden = !setupComplete || !dirty;
        instance.selectorErrors.forEach(function (element, key) {
            var selectorError = errors[key] && (key !== 'local' || view.querySelector('.localSource').value === 'regions')
                ? errors[key] : '';
            var selectorMessage = selectorError ? ': ' + selectorError : '';
            if (element.textContent !== selectorMessage) element.textContent = selectorMessage;
            element.hidden = !selectorError;
            if (element.validationControl) {
                if (selectorError) {
                    element.validationControl.setAttribute('aria-invalid', 'true');
                    element.validationControl.setAttribute('aria-errormessage', element.id);
                } else {
                    element.validationControl.removeAttribute('aria-invalid');
                    element.validationControl.removeAttribute('aria-errormessage');
                }
            }
        });
        [['.localValidation', 'local'], ['.favoritesValidation', 'presets']].forEach(function (entry) {
            var element = view.querySelector(entry[0]);
            var error = errors[entry[1]] || '';
            if (element.textContent !== error) element.textContent = error;
            element.hidden = !errors[entry[1]];
        });
        function validity(selector, invalid, errorId) {
            var field = view.querySelector(selector);
            if (invalid) {
                field.setAttribute('aria-invalid', 'true');
                field.setAttribute('aria-errormessage', errorId);
            } else {
                field.removeAttribute('aria-invalid');
                field.removeAttribute('aria-errormessage');
            }
        }
        var source = view.querySelector('.localSource').value;
        validity('.txtUsername', !!errors.presets, 'tuneInFavoritesValidation');
        validity('.txtLatLon', !!errors.local && source === 'coordinates', 'tuneInLocalValidation');
        validity('.localSource', !!errors.local && source !== 'coordinates' && source !== 'regions', 'tuneInLocalValidation');
    }

    function setupChanged(instance) {
        instance.setupDirty = true;
        renderReadiness(instance);
    }

    function expandFilteringGroups(instance) {
        ['.categoriesSummary', '.stationSelectionsSummary'].forEach(function (selector) {
            instance.view.querySelector(selector).parentNode.open = true;
        });
    }

    function showSaveHistory(instance, saved, filteringConfigured) {
        var view = instance.view;
        view.querySelector('.globalSummary').parentNode.setAttribute('data-saved', String(saved));
        view.querySelector('.settingsSavedState').textContent = saved ? localizedText("inline.9643f87bd7ea234d5d7a", ' - Saved') : '';
        var browsing = view.querySelector('.browsingSummary').parentNode;
        browsing.setAttribute('data-filtering-configured', String(!!filteringConfigured));
        view.querySelector('.filteringConfiguredState').textContent = filteringConfigured ? localizedText("inline.0e947a08d200538293b7", ' - Configured') : '';
        browsing.open = !filteringConfigured;
        ['.globalSummary', '.categoriesSummary', '.stationSelectionsSummary'].forEach(function (selector) {
            view.querySelector(selector).parentNode.open = !saved;
        });
        if (browsing.open) expandFilteringGroups(instance);
        if (saved) {
            view.querySelector('.selectors').childNodes.forEach(function (section) { section.open = false; });
        }
    }

    function editing(instance) {
        var disabled = !!editingBlocked(instance);
        var catalogDisabled = disabled || !browsingSelected(instance);
        var namingDisabled = disabled || !instance.libraryNameState || instance.libraryNameState.busy
            || instance.libraryNameState.current === null;
        instance.view.querySelector('.tuneInLibraryName').disabled = namingDisabled;
        instance.view.querySelector('.tuneInLibraryNameSave').disabled = namingDisabled;
        instance.view.querySelector('.tuneInLibraryNameReset').disabled = namingDisabled;
        instance.view.querySelector('.tuneInLibraryNameReload').disabled =
            !instance.libraryNameState || instance.libraryNameState.busy;
        instance.view.querySelector('.loginFields').disabled = catalogDisabled;
        instance.view.querySelector('.configurationFields').disabled = catalogDisabled;
        instance.view.querySelectorAll('.globalFields').forEach(function (fields) { fields.disabled = disabled; });
        diagnosticsRepositoryControls(instance);
        instance.view.querySelector('.artworkUpload').disabled = disabled || !!instance.artworkBusy || !!instance.artworkPreflight;
        instance.view.querySelector('.artworkFile').disabled = disabled || !!instance.artworkBusy || !!instance.artworkPreflight;
        instance.view.querySelector('.hideRegionalGenres').disabled = catalogDisabled;
        instance.view.querySelector('.includeMusicSubgenres').disabled = catalogDisabled;
        instance.view.querySelector('.allowPartialCatalogImport').disabled = catalogDisabled;
        instance.view.querySelector('.enableOverlappedCategoryDiscovery').disabled = catalogDisabled;
        instance.view.querySelector('.apiRequestIntervalSeconds').disabled = catalogDisabled;
        instance.view.querySelector('.maximumSimultaneousCatalogRequests').disabled = catalogDisabled;
        instance.view.querySelector('.maximumRateLimitWaitMinutes').disabled = catalogDisabled;
        instance.view.querySelector('.maximumConsecutiveRateLimitRetries').disabled = catalogDisabled;
        instance.view.querySelector('.enableForbiddenRetries').disabled = catalogDisabled;
        instance.view.querySelector('.maximumForbiddenRetries').disabled = catalogDisabled;
        instance.view.querySelector('.importDeadlineHours').disabled = catalogDisabled;
        instance.view.querySelector('.discoveryDeadlineHours').disabled = catalogDisabled;
        instance.view.querySelector('.maxStationCount').disabled = catalogDisabled;
        instance.view.querySelector('.traversalDepthLimit').disabled = catalogDisabled;
        instance.view.querySelector('.podcastEpisodeOrder').disabled = catalogDisabled;
        instance.view.querySelector('.libraryLanguage').disabled = catalogDisabled;
        instance.view.querySelector('.enableCatalogIdentityDiagnostics').disabled = catalogDisabled;
        instance.view.querySelector('.captureCatalogErrorResponse').disabled = catalogDisabled;
        instance.view.querySelector('.verifyStoredLibraryAfterImport').disabled = catalogDisabled;
        instance.view.querySelector('.storedLibraryObservationSeconds').disabled = catalogDisabled
            || !instance.view.querySelector('.verifyStoredLibraryAfterImport').checked;
        instance.view.querySelector('.allowDirectHlsPlayback').disabled = catalogDisabled;
        instance.view.querySelector('.enableDiscoveryProgressiveImport').disabled = catalogDisabled;
        progressiveSettings.forEach(function (setting) {
            instance.view.querySelector(setting[1]).disabled = catalogDisabled
                || !instance.view.querySelector('.enableDiscoveryProgressiveImport').checked;
        });
        var saveDisabled = disabled || instance.channelScheduleChecks.size > 0;
        instance.view.querySelector('.tuneInSettingsSave').disabled = saveDisabled;
        instance.view.querySelector('.scheduleSettingsSave').disabled = saveDisabled;
        instance.refreshCategoryRows.forEach(function (row) { row.schedule.disabled = catalogDisabled || instance.channelScheduleChecks.size > 0; });
        var toggle = instance.view.querySelector('.settingsLocked');
        var active = instance.refreshBusy || instance.refreshAction || maintenanceInProgress(instance);
        toggle.disabled = !!instance.openingLock || !!instance.openLockFailed || typeof instance.settingsLocked !== 'boolean' || !!instance.lockChanging || !!instance.saving || !!instance.optionalSaving ||
            !instance.refreshAvailable || !!active;
        var confirmed = !instance.refreshAvailable || instance.openingLock || instance.openLockFailed ? undefined : active ? true : instance.settingsLocked;
        toggle.checked = instance.lockChanging ? instance.lockRequested : confirmed === true;
        var state = instance.view.querySelector('.settingsLockState');
        state.textContent = confirmed === true ? localizedText("inline.a424e33d90931d1ed22f", 'Locked') : confirmed === false ? localizedText("inline.531c7b28abf276004c35", 'Unlocked') : localizedText("inline.0dfe1d63c9d868967e5d", 'Checking');
        state.setAttribute('data-lock-state', confirmed === true ? 'locked' : confirmed === false ? 'unlocked' : 'unknown');
        var note = instance.view.querySelector('.settingsLockStatus');
        var refreshNotice = !instance.lockError && !instance.saving && !instance.lockChanging &&
            !maintenanceInProgress(instance) && (instance.refreshBusy || instance.refreshAction);
        var text = instance.lockError ? messages[instance.lockError] : (instance.saving ? messages.lockSaving :
            instance.lockChanging ? messages.lockUpdating :
            maintenanceInProgress(instance) ? messages.lockMaintenance :
            instance.refreshBusy || instance.refreshAction ? messages.lockRefresh :
            !instance.refreshAvailable ? messages.lockUnavailable :
            typeof confirmed === 'boolean' ? '' : messages.lockReading);
        var indicator = instance.view.querySelector('.settingsLockRefreshIndicator');
        if (indicator.hidden === !!refreshNotice) indicator.hidden = !refreshNotice;
        feedbackMessage(instance.view.querySelector('.settingsLockStatusText'), refreshNotice ? ' - ' + text : text);
        note.setAttribute('data-error', String(!!instance.lockError && !!text));
        note.setAttribute('data-refreshing', String(!!refreshNotice));
        if (note.hidden !== !text) note.hidden = !text;
        if (refreshNotice) note.setAttribute('tabindex', '0');
        else note.removeAttribute('tabindex');
        renderOptionalChecks(instance, instance.refreshStatus);
        showArtworkConfirmation(instance);
    }

    function changeSettingsLock(instance) {
        var toggle = instance.view.querySelector('.settingsLocked');
        if (toggle.disabled || !instance.refreshVisible) return;
        var epoch = instance.viewEpoch;
        instance.lockRequested = toggle.checked;
        instance.lockChanging = true;
        instance.lockError = '';
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        editing(instance);
        var write = writeSettingsLock(instance.lockRequested).then(function (locked) {
            if (epoch === instance.viewEpoch) {
                instance.settingsLocked = locked;
            }
        }).catch(function () {
            if (epoch !== instance.viewEpoch) return;
            instance.settingsLocked = undefined;
            instance.lockError = 'lockChangeFailed';
        }).then(function () {
            instance.lockChanging = false;
            if (!instance.refreshVisible) return;
            editing(instance);
            pollStatus(instance, instance.viewEpoch);
        });
        instance.lockWriteQueue = write;
        return write;
    }

    function isChannelRefreshTask(task) {
        return !!task && (task.Key === 'RefreshInternetChannels' || task.Name === 'Refresh Internet Channels');
    }

    function readChannelRefreshScheduled() {
        var timer;
        var timeout = new Promise(function (resolve, reject) {
            timer = setTimeout(function () { reject(new Error('Scheduled tasks check timed out.')); }, 10000);
        });
        return Promise.race([
            ApiClient.ajax({ type: 'GET', dataType: 'json', url: ApiClient.getUrl('ScheduledTasks') }),
            timeout
        ])
            .then(function (tasks) {
                if (!Array.isArray(tasks)) throw new Error('Invalid scheduled tasks response.');
                return tasks.filter(isChannelRefreshTask)
                    .some(function (task) { return (task.Triggers || []).length > 0; });
            }).finally(function () { clearTimeout(timer); });
    }

    function renderScheduleCheck(instance) {
        var checking = instance.channelScheduleChecks.size > 0;
        var failed = instance.channelScheduleErrors.size > 0;
        scheduleFeedback(instance, '.scheduleCheckStatus',
            (checking ? localizedText("inline.2ca9747cb440aadf0513", 'Checking Emby\'s channel refresh schedule. ') : '') +
            (failed ? localizedText("inline.9e85929e747d94411d50", 'Could not check Emby\'s channel refresh schedule; overlap is unknown. Check Advanced > Scheduled Tasks before saving.') : ''),
            failed);
        editing(instance);
    }

    function closeChannelScheduleDialog(instance) {
        instance.channelSchedulePending = null;
        var dialog = instance.view.querySelector('.channelScheduleDialog');
        if (dialog.open) dialog.close();
    }

    function adjustChannelSchedule(instance) {
        var pending = instance.channelSchedulePending;
        closeChannelScheduleDialog(instance);
        if (!pending) return;
        pending.schedule.value = String(pending.previous);
        instance.refreshSchedules.set(pending.category, pending.previous);
        renderScheduleChanges(instance);
        renderReadiness(instance);
        pending.schedule.focus();
    }

    function confirmChannelSchedule(instance, name, category, schedule, previous) {
        var epoch = instance.viewEpoch;
        var requested = schedule.value;
        var check = {};
        instance.channelScheduleChecks.set(category, check);
        renderScheduleCheck(instance);
        var label = (Array.prototype.find.call(schedule.childNodes || schedule.options || [], function (option) {
            return option.value === requested;
        }) || {}).textContent || '';
        return readChannelRefreshScheduled().then(function (scheduled) {
            if (epoch !== instance.viewEpoch || instance.channelScheduleChecks.get(category) !== check) return;
            instance.channelScheduleChecks.delete(category);
            instance.channelScheduleErrors.delete(category);
            renderScheduleCheck(instance);
            if (!scheduled || schedule.value !== requested) return;
            var dialog = instance.view.querySelector('.channelScheduleDialog');
            instance.channelSchedulePending = { category: category, schedule: schedule, previous: previous };
            instance.view.querySelector('.channelScheduleText').textContent =
                formatMessage('scheduleConfirmation', { category: name, schedule: label });
            if (!dialog.open) dialog.showModal();
        }, function (error) {
            console.error('Unable to check the Refresh Internet Channels schedule.', error);
            if (epoch !== instance.viewEpoch || instance.channelScheduleChecks.get(category) !== check) return;
            instance.channelScheduleChecks.delete(category);
            instance.channelScheduleErrors.add(category);
            renderScheduleCheck(instance);
        });
    }

    function writeSettingsLock(locked) {
        return ApiClient.ajax({
            type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/SettingsLock'),
            data: JSON.stringify({ Locked: locked })
        }).then(function (result) {
            if (result.Locked !== locked) throw new Error('TuneIn did not confirm the requested lock state.');
            return result.Locked;
        });
    }

    function lockSettingsOnOpen(instance, epoch) {
        instance.openingLock = true;
        instance.openLockFailed = false;
        var previous = Promise.all([instance.openLockQueue || Promise.resolve(), instance.lockWriteQueue || Promise.resolve()]);
        var request = previous.then(function () {
            if (epoch !== instance.viewEpoch) return;
            return ApiClient.ajax({
                type: 'POST', dataType: 'json', url: ApiClient.getUrl('TuneIn/SettingsLock/OnOpen')
            }).then(function (result) {
                if (!result || typeof result.Locked !== 'boolean') throw new Error('Invalid settings lock response.');
                if (epoch !== instance.viewEpoch) return;
                instance.settingsLocked = result.Locked;
                instance.openingLock = false;
                editing(instance);
            });
        }).catch(function (error) {
            if (epoch !== instance.viewEpoch) return;
            console.error('Unable to lock TuneIn settings on opening.', error);
            instance.openingLock = false;
            instance.openLockFailed = true;
            instance.settingsLocked = undefined;
            instance.lockError = 'lockConfirmFailed';
            editing(instance);
        });
        instance.openLockQueue = request;
    }

    var httpStatusLabels = {
        400: ["inline.7c41b898c5da0cfa4aa0", 'Bad Request'],
        401: ["inline.d089c8a9fc28e4e50223", 'Unauthorized'],
        403: ["inline.78342a0905a72ce44da0", 'Forbidden'],
        404: ["inline.0019dfc4b32d63c1392a", 'Not Found'],
        408: ["inline.00eaf86be2967e16a405", 'Request Timeout'],
        429: ["inline.3850dfdbf4489250268b", 'Too Many Requests'],
        500: ["inline.e41656eb2ba6c6293bf6", 'Internal Server Error'],
        502: ["inline.8bc36331ef8b0fc6c198", 'Bad Gateway'],
        503: ["inline.f6fc3c777e463ecb2820", 'Service Unavailable'],
        504: ["inline.d2c6262a999d448de3f6", 'Gateway Timeout']
    };

    function httpStatusLabel(code) {
        var status = httpStatusLabels[code];
        return status ? localizedText(status[0], status[1])
            : localizedText("inline.63f4726e08f8349a5b73", 'Unexpected response');
    }

    function formatDuration(seconds) {
        if (typeof seconds !== 'number' || !isFinite(seconds) || seconds < 0) return null;
        seconds = Math.floor(seconds);
        var hours = Math.floor(seconds / 3600);
        var minutes = Math.floor((seconds % 3600) / 60);
        var remaining = seconds % 60;
        if (hours) return formatMessage('durationHours', { hours: formattedNumber(hours), minutes: formattedNumber(minutes, { minimumIntegerDigits: 2 }) });
        if (minutes) return formatMessage('durationMinutes', { minutes: formattedNumber(minutes), seconds: formattedNumber(remaining, { minimumIntegerDigits: 2 }) });
        return formatMessage('durationSeconds', { seconds: formattedNumber(seconds) });
    }

    function elapsedSeconds(status) {
        if (!status.StartedUtc) return null;
        var started = new Date(status.StartedUtc).getTime();
        if (!isFinite(started)) return null;
        var ended = status.Busy ? Date.now() : new Date(status.FinishedUtc).getTime();
        return isFinite(started) && isFinite(ended) ? Math.max(0, (ended - started) / 1000) : null;
    }

    function progressAgeSeconds(status) {
        if (!status.LastProgressUtc) return null;
        var lastProgress = new Date(status.LastProgressUtc).getTime();
        return isFinite(lastProgress) ? Math.max(0, (Date.now() - lastProgress) / 1000) : null;
    }

    function categoryOutcome(state) {
        return /^(Imported|Unchanged|Completed)$/.test(state) ? 'Completed'
            : /^Limited\b/.test(state) ? 'Limited'
            : /^(Partial|Incomplete)\b/.test(state) ? 'Partial'
            : /^Needs refresh\b/.test(state) ? 'NeedsRefresh'
            : /^(Failed|Error|Timed out|TimedOut)$/.test(state) ? 'Error' : '';
    }

    function recoveryAffectsCategory(status, category) {
        if (status.Busy) return false;
        if (status.HasUnassociatedRecovery) return true;
        var debts = status.RecoveryDebts || [];
        if (debts.length) return debts.some(function (debt) {
            return !debt.ImportWasScoped || debt.Category === category;
        });
        return !!status.DirtyCategory && (!status.DirtyImportWasScoped || category === status.DirtyCategory);
    }

    function categoryStatusOutcome(status, category, state) {
        var outcome = categoryOutcome(state);
        var needsReconciliation = recoveryAffectsCategory(status, category.Category);
        return needsReconciliation && outcome !== 'Error' && outcome !== 'Partial' ? 'NeedsRefresh' : outcome;
    }

    function setRefreshOutcome(instance, outcome, text, refreshing) {
        instance.refreshSection.setAttribute('data-outcome', outcome);
        instance.refreshSection.setAttribute('data-refreshing', String(!!refreshing));
        instance.view.querySelector('.refreshOverall').textContent = formatMessage('overall', { status: text });
    }

    function renderOptionalChecks(instance, status) {
        var view = instance.view;
        var selected = status && status.SkipOptionalStartupChecks;
        var eligible = !!status && status.OptionalChecksEligible === true;
        var toggle = view.querySelector('.skipOptionalChecks');
        toggle.checked = selected === true;
        var blocked = !!editingBlocked(instance);
        toggle.disabled = blocked || (!eligible && selected !== true);
    }

    function saveOptionalChecks(instance, skip) {
        if (editingBlocked(instance) || !instance.refreshStatus) return;
        var epoch = instance.viewEpoch;
        instance.optionalSaving = true;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        editing(instance);
        feedbackMessage(instance.view.querySelector('.optionalChecksMessage'), localizedText("inline.b78bb0e136a594c6b3ce", 'Saving artwork check preference...'));
        return ApiClient.ajax({
            type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/OptionalChecks/Preference'), data: JSON.stringify({ Skip: skip })
        }).then(function (result) {
            if (epoch !== instance.viewEpoch) return;
            instance.refreshStatus.SkipOptionalStartupChecks = result.SkipOptionalStartupChecks;
            feedbackMessage(instance.view.querySelector('.optionalChecksMessage'), skip
                ? localizedText("inline.88fac8a7526ed77513b9", 'Automatic artwork checks will be skipped.') : localizedText("inline.6d2fe1d2f1e8f98154dc", 'Automatic artwork checks are enabled.'));
        }, function () {
            if (epoch === instance.viewEpoch)
                feedbackMessage(instance.view.querySelector('.optionalChecksMessage'),
                    localizedText("inline.eb7d257cb727010b7f26", 'Could not confirm the artwork check preference. Checking the server again.'), true);
        }).then(function () {
            instance.optionalSaving = false;
            if (epoch !== instance.viewEpoch) return;
            refreshControls(instance, false);
            pollStatus(instance, epoch);
        });
    }

    function runOptionalChecks(instance) {
        if (instance.optionalChecking) return;
        var epoch = instance.viewEpoch;
        instance.optionalChecking = true;
        instance.view.querySelector('.optionalChecksRun').disabled = true;
        feedbackMessage(instance.view.querySelector('.optionalChecksStatus'), localizedText("inline.aa19b8b0b0bcb2e3ebd5", 'Checking artwork packs...'));
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        var generation = instance.refreshGeneration;
        var storage = checkArtworkStorage(instance);
        return Promise.all([storage, ApiClient.ajax({
            type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/Status', { CheckOptional: true })
        }).then(function (status) {
            if (epoch === instance.viewEpoch && generation === instance.refreshGeneration) renderArtworkPacks(instance, status);
        }, function () {
            if (epoch === instance.viewEpoch && generation === instance.refreshGeneration) {
                renderArtworkPacks(instance, null);
                feedbackMessage(instance.view.querySelector('.optionalChecksStatus'), localizedText("inline.9a98510cec9d5a598ed3", 'Artwork checks failed; status is unavailable. Try again.'), true);
            }
        })]).then(function () {
            instance.optionalChecking = false;
            instance.view.querySelector('.optionalChecksRun').disabled = false;
        });
    }

    function artworkStorageMessage(result) {
        if (!result) return '';
        if (result.MessageCode === 'Writable' || (!result.MessageCode && result.Writable === true)) {
            var configured = typeof result.ConfiguredFolder === 'string' ? result.ConfiguredFolder : null;
            var resolved = typeof result.ResolvedFolder === 'string' ? result.ResolvedFolder : null;
            if (configured === null || resolved === null) {
                var match = /^Artwork storage is writable\. Configured folder: '(.*)'\. Resolved folder: '(.*)'\.$/.exec(result.Message || '');
                if (match) { configured = match[1]; resolved = match[2]; }
            }
            if (configured !== null && resolved !== null)
                return localizedText("inline.51400f467dd494272666", 'Artwork storage is writable. Configured folder: \'{configured}\'. Resolved folder: \'{resolved}\'.',
                    { configured: configured, resolved: resolved });
        } else if (result.MessageCode === 'PathUnavailable') {
            return localizedText("inline.36b1a2064fa24f558c7d", 'The artwork storage path is unavailable. Check that the Emby service account can create, rename and delete files in the artwork folder and that its filesystem or container mount is writable.');
        } else if (result.MessageCode === 'CheckFailed') {
            return localizedText("inline.3d17f54b4c82bac2374f", 'Artwork storage check failed for \'{folder}\': {detail} Check that the Emby service account can create, rename and delete files in the artwork folder and that its filesystem or container mount is writable.',
                { folder: result.ConfiguredFolder || '', detail: serverMessageText(result.FailureDetail || '') });
        }
        return result.Message || '';
    }

    function renderArtworkStorage(instance, result) {
        var writable = result && result.Writable;
        var view = instance.view;
        view.querySelector('.artworkStorageHeader').textContent = writable === false
            ? localizedText("inline.147c4fe22a1340c7b9f4", ' - Artwork pack storage unavailable') : writable === true ? '' : localizedText("inline.2364dd7ba09f6ab4a895", ' - Artwork storage status unknown');
        feedbackMessage(view.querySelector('.artworkStorageMessage'), result && result.Message
            ? artworkStorageMessage(result) : localizedText("inline.1defde4011da2fdd73be", 'Artwork storage status is unknown. Run Checks Now to retry.'), writable !== true);
        view.querySelector('.readinessArtwork').textContent = writable === true
            ? localizedText("inline.5e39b73ff87101626fb6", 'Advisory: Artwork storage is writable.')
            : writable === false ? localizedText("inline.babca1991f73ab588d82", 'Advisory: Artwork storage is unavailable; see Custom Artwork Packs for guidance.')
            : localizedText("inline.dccad8995bd5a79475fa", 'Advisory: Artwork storage status is unknown; run checks to retry.');
    }

    function checkArtworkStorage(instance) {
        var epoch = instance.viewEpoch;
        var generation = instance.artworkStorageGeneration = (instance.artworkStorageGeneration || 0) + 1;
        return ApiClient.ajax({ type: 'POST', dataType: 'json', url: ApiClient.getUrl('TuneIn/Artwork/CheckStorage') })
            .then(function (result) {
                if (!result || typeof result.Writable !== 'boolean') throw new Error('Invalid artwork storage status.');
                if (epoch === instance.viewEpoch && generation === instance.artworkStorageGeneration)
                    renderArtworkStorage(instance, result);
                return result;
            }).catch(function () {
                var result = { Writable: null, Message: localizedText("inline.0bd1980c079f6ada5454", 'Could not check artwork storage. Verify the server connection and administrator access, then retry.') };
                if (epoch === instance.viewEpoch && generation === instance.artworkStorageGeneration)
                    renderArtworkStorage(instance, result);
                return result;
            });
    }

    function renderArtworkPacks(instance, status) {
        var packs = status && (status.artworkPacks || status.ArtworkPacks);
        if (!Array.isArray(packs)) packs = [];
        var dates = packs.map(function (pack) { return pack && (pack.CheckedUtc || pack.checkedUtc); })
            .filter(function (value) { return value && !isNaN(Date.parse(value)); });
        var deferred = !!status && status.ArtworkChecksDeferred === true;
        feedbackMessage(instance.view.querySelector('.optionalChecksStatus'), !status ? localizedText("inline.ccff10dbbf96d33ab802", 'Artwork status unavailable.')
            : dates.length ? formatMessage(deferred ? 'artworkCheckedDeferred' : 'artworkChecked',
                { time: new Date(Math.min.apply(null, dates.map(Date.parse))).toLocaleString(activeLocalization ? activeLocalization.locale : undefined) })
            : deferred ? localizedText("inline.68c5bb3b474534c15add", 'Artwork checks deferred; run checks now to see pack status.')
            : localizedText("inline.ee4e9cdf9d75db9b11d0", 'Artwork check time unavailable.'));
        function field(pack, name) {
            return pack && (pack[name] != null ? pack[name] : pack[name.charAt(0).toUpperCase() + name.slice(1)]);
        }
        function count(pack, name) {
            var value = field(pack, name);
            return typeof value === 'number' && isFinite(value) && value >= 0 && Math.floor(value) === value
                ? value : null;
        }
        [
            { selector: 'Genres', scopes: ['genres', 'genre', 'musicgenres', 'musicgenre'] },
            { selector: 'Languages', scopes: ['languages', 'language'] },
            { selector: 'Locations', scopes: ['locations', 'location'] },
            { selector: 'Categories', scopes: ['categories', 'category'] }
        ].forEach(function (scope) {
            var pack = packs.find(function (item) {
                var name = field(item, 'scope');
                return typeof name === 'string' && scope.scopes.includes(name.toLowerCase().replace(/[^a-z]/g, ''));
            });
            var state = field(pack, 'status');
            var installed = count(pack, 'installedCount');
            var matched = count(pack, 'matchedCount');
            var modified = state === 'identified' ? count(pack, 'modifiedCount') : null;
            var added = state === 'identified' ? count(pack, 'addedCount') : null;
            var name = field(pack, 'name');
            var path = field(pack, 'path');
            instance.view.querySelector('.artwork' + scope.selector + 'Name').textContent =
                state === 'identified' && typeof name === 'string' && name.trim() ? name
                : state === 'identified' ? localizedText("inline.3a295d81966313c1dcbf", 'Pack name unavailable')
                : state === 'missing' && installed === 0 ? localizedText("inline.4e92b715238759f91686", 'Default artwork')
                : state === 'missing' ? localizedText("inline.42fe88523537fbcec8f8", 'No pack metadata')
                : state === 'invalid' ? localizedText("inline.a23bc8abd6e70687723d", 'Invalid pack metadata')
                : state === 'unsupported' ? localizedText("inline.2c4c8567e5b3d8b35f3f", 'Legacy or unsupported pack: install a schema 2 pack; existing files are unchanged')
                : state === 'deferred' ? localizedText("inline.1b2780a5a26d5f417f7d", 'Check deferred')
                : localizedText("inline.7eb5af92e49c32f0e220", 'Status unavailable');
            var images = [];
            if (installed !== null) images.push(formatMessage('artworkInstalled', { count: formattedNumber(installed) }));
            if (matched !== null) images.push(formatMessage('artworkMatched', { count: formattedNumber(matched) }));
            instance.view.querySelector('.artwork' + scope.selector + 'Images').textContent =
                images.length ? images.join(', ') : localizedText("inline.ca184496974204a0bd3f", 'Unavailable');
            instance.view.querySelector('.artwork' + scope.selector + 'Path').textContent =
                typeof path === 'string' && path.trim() ? path : localizedText("inline.72a50ac9b558862adf69", 'Folder unavailable');
            var changes = [];
            if (modified !== null) changes.push(formatMessage('artworkModified', { count: formattedNumber(modified) }));
            if (added !== null) changes.push(formatMessage('artworkAdded', { count: formattedNumber(added) }));
            instance.view.querySelector('.artwork' + scope.selector + 'Changes').textContent =
                changes.length ? '(' + changes.join(', ') + ')' : localizedText("inline.23b02c3848d6dad6db19", '(change counts unavailable)');
        });
    }

    function artworkError(error) {
        return error && error.responseJSON && error.responseJSON.ResponseStatus &&
            error.responseJSON.ResponseStatus.Message || error && error.message || localizedText("inline.676bb034b293f035a582", 'Check the server logs and try again.');
    }

    function pollArtwork(instance, epoch) {
        if (!instance.artworkBusy || instance.artworkOperation || epoch !== instance.viewEpoch) return;
        ApiClient.ajax({ type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Artwork/Status') })
            .then(function (status) {
                if (!instance.artworkBusy || instance.artworkOperation || epoch !== instance.viewEpoch) return;
                var state = status.State || status.state;
                var labels = { uploading: localizedText("inline.339e539730529bfe71c7", 'Uploading artwork pack...'), validating: localizedText("inline.965d16756626610b7849", 'Validating artwork pack...'),
                    scanning: localizedText("inline.b1b9bd4df58318425639", 'Scanning staged artwork...'), installing: localizedText("inline.ab5b63d101126982713d", 'Installing artwork pack...') };
                if (labels[state]) feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), labels[state]);
            }, function () {
                if (instance.artworkBusy && !instance.artworkOperation && epoch === instance.viewEpoch)
                    feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.bd75cad897cc70eef4c4", 'Waiting for artwork status...'));
            }).then(function () {
                if (instance.artworkBusy && !instance.artworkOperation && epoch === instance.viewEpoch)
                    instance.artworkTimer = setTimeout(function () { pollArtwork(instance, epoch); }, 1500);
            });
    }

    function awaitArtworkResult(instance, operation, epoch, current) {
        if (current && !current()) return Promise.resolve();
        return ApiClient.ajax({ type: 'GET', dataType: 'json',
            url: ApiClient.getUrl('TuneIn/Artwork/Status', { Operation: operation, t: Date.now() }) }).then(function (status) {
            if (current && !current()) return;
            var state = status.State || status.state;
            var result = status.Result || status.result;
            if (state === 'error') throw new Error(status.Message || status.message || localizedText("inline.5981575cbb82a5ef11c6", 'Artwork validation failed.'));
            if (state === 'awaiting confirmation' && result) return result;
            if (state !== 'uploading' && state !== 'validating' && state !== 'scanning' && state !== 'awaiting confirmation')
                throw new Error(localizedText("inline.ad7575a2029c78ad66cd", 'Artwork processing status is unavailable. Upload the pack again.'));
            if (instance.refreshVisible) {
                var labels = { uploading: localizedText("inline.339e539730529bfe71c7", 'Uploading artwork pack...'), validating: localizedText("inline.965d16756626610b7849", 'Validating artwork pack...'),
                    scanning: localizedText("inline.b1b9bd4df58318425639", 'Scanning staged artwork...'), 'awaiting confirmation': localizedText("inline.364ec16e67ed2f8906c0", 'Finishing artwork verification...') };
                feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), labels[state]);
            }
            return new Promise(function (resolve) { setTimeout(resolve, 1500); })
                .then(function () { return awaitArtworkResult(instance, operation, epoch, current); });
        });
    }

    function uploadArtwork(instance, file) {
        if (!file || instance.artworkBusy) return;
        if (editingBlocked(instance)) {
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.5eafb5eb78e416f34368", 'Unlock settings and wait for active work before verifying artwork.'), true);
            return;
        }
        var epoch = instance.viewEpoch;
        if (file.size > 768 * 1024 * 1024) {
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.ae2d03376285b4c0cb4d", 'The ZIP exceeds the 768 MiB upload limit.'), true);
            return;
        }
        instance.artworkBusy = true;
        instance.artworkVerificationError = null;
        instance.view.querySelector('.artworkUpload').disabled = true;
        feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.339e539730529bfe71c7", 'Uploading artwork pack...'));
        pollArtwork(instance, epoch);
        // Emby's ajax helper form-encodes non-string data, including File objects.
        var request = { url: ApiClient.getUrl('TuneIn/Artwork/Upload'), headers: { 'Content-Type': 'application/zip', accept: 'application/json' } };
        ApiClient.setAuthorizationInfoIntoRequest(request);
        return fetch(request.url, { method: 'POST', headers: request.headers, body: file, credentials: 'same-origin' })
            .then(function (response) {
                if (response.ok) return response.json();
                return response.text().then(function (body) {
                    var error = new Error(body.trim().slice(0, 500) || formatMessage('artworkUploadHttpError', { code: response.status }));
                    try { error.responseJSON = JSON.parse(body); } catch (parseError) { /* Emby can return plain text. */ }
                    throw error;
                });
            }).then(function (result) {
            if (!result.Operation) return result;
            instance.artworkOperation = result.Operation;
            clearTimeout(instance.artworkTimer);
            return awaitArtworkResult(instance, result.Operation, epoch);
        }).then(function (result) {
            return finishArtworkVerification(instance, result);
        }).catch(function (error) {
            instance.artworkVerificationError = formatMessage('artworkError', { error: artworkError(error) });
            if (instance.refreshVisible)
                feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), instance.artworkVerificationError, true);
        }).then(function () {
            instance.artworkBusy = false;
            instance.artworkOperation = null;
            clearTimeout(instance.artworkTimer);
            if (instance.refreshVisible) {
                editing(instance);
            }
        });
    }

    function finishArtworkVerification(instance, result) {
        instance.artworkPending = result;
        instance.artworkVerificationError = null;
        if (result.ScanStatus !== 'Clean' && result.ScanStatus !== 'Not scanned') {
            return discardArtwork(instance).then(function () {
                if (instance.refreshVisible)
                    feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.f89a60fc94f19093f150", 'Artwork scan status was invalid. Upload the pack again.'), true);
            });
        }
    }

    function showArtworkConfirmation(instance) {
        var result = instance.artworkPending;
        if (!result || !instance.refreshVisible || instance.artworkBusy) return;
        if (editingBlocked(instance)) {
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'),
                localizedText("inline.a35ad2830b0e9934c8db", 'Artwork verification is complete. Unlock settings and wait for active work to review the pack.'));
            return;
        }
        var dialog = instance.view.querySelector('.artworkConfirmDialog');
        if (dialog.open) return;
        var unscanned = result.ScanStatus === 'Not scanned';
        instance.view.querySelector('.artworkConfirmText').textContent = formatMessage('artworkConfirmation', {
            name: result.Name, scope: result.Scope, count: formattedNumber(result.ImageCount),
            scan: unscanned ? messages.artworkScanNotScanned : messages.artworkScanClean,
            destination: result.Destination
        }, result.ImageCount);
        instance.view.querySelector('.artworkConfirmError').textContent = '';
        instance.view.querySelector('.artworkUnscannedLabel').hidden = !unscanned;
        instance.view.querySelector('.artworkApproveUnscanned').checked = false;
        instance.view.querySelector('.artworkInstall').disabled = unscanned;
        dialog.showModal();
        feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.632af4e2a1e5ff3714b7", 'Validation complete. Confirm installation.'));
    }

    function recoverArtwork(instance, epoch) {
        if (instance.artworkBusy || instance.artworkPending) return;
        var recovery = instance.artworkRecovery = {};
        instance.artworkBusy = true;
        function current() { return instance.artworkRecovery === recovery && epoch === instance.viewEpoch && instance.refreshVisible; }
        function finish() {
            if (instance.artworkRecovery !== recovery) return;
            instance.artworkRecovery = null;
            instance.artworkOperation = null;
            instance.artworkBusy = false;
            if (instance.refreshVisible) editing(instance);
        }
        function check() {
            if (!current()) return;
            ApiClient.ajax({ type: 'GET', dataType: 'json',
                url: ApiClient.getUrl('TuneIn/Artwork/Status', { Recover: true, t: Date.now() }) }).then(function (status) {
                if (!current()) return;
                var operation = status.Operation || status.operation;
                if (operation) {
                    instance.artworkOperation = operation;
                    return awaitArtworkResult(instance, operation, epoch, current).then(function (result) {
                        if (current()) return finishArtworkVerification(instance, result);
                    });
                }
                if (status.State === 'uploading') {
                    feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.339e539730529bfe71c7", 'Uploading artwork pack...'));
                    instance.artworkTimer = setTimeout(check, 1500);
                    return;
                }
                if (status.State === 'error')
                    feedbackMessage(instance.view.querySelector('.artworkUploadMessage'),
                        formatMessage('artworkError', { error: status.Message || localizedText("inline.5981575cbb82a5ef11c6", 'Artwork validation failed.') }), true);
                finish();
            }).catch(function (error) {
                if (!current()) return;
                feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), formatMessage('artworkError', { error: artworkError(error) }), true);
                finish();
            }).then(function () {
                if (current() && instance.artworkOperation) {
                    instance.artworkOperation = null;
                    finish();
                }
            });
        }
        check();
    }

    function discardArtwork(instance) {
        var epoch = instance.viewEpoch;
        var pending = instance.artworkPending;
        instance.artworkPending = null;
        var dialog = instance.view.querySelector('.artworkConfirmDialog');
        if (dialog.open) dialog.close();
        if (!pending) return;
        return ApiClient.ajax({ type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/Artwork/Discard'), data: JSON.stringify({ Token: pending.Token }) })
            .then(function () {
                if (epoch === instance.viewEpoch) feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.fa7b86afe6745dc3a509", 'Artwork installation cancelled.'));
            }, function () {
                if (epoch === instance.viewEpoch) feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.fc360b8893c2cdc8b7ed", 'Could not discard staged artwork; it will expire.'), true);
            });
    }

    function installArtwork(instance) {
        var pending = instance.artworkPending;
        if (!pending || instance.artworkBusy) return;
        if (editingBlocked(instance)) {
            instance.view.querySelector('.artworkConfirmError').textContent = localizedText("inline.25098f5ac972e0223557", 'Unlock settings and wait for active work before installing artwork.');
            return;
        }
        var unscanned = pending.ScanStatus === 'Not scanned';
        if (unscanned && !instance.view.querySelector('.artworkApproveUnscanned').checked) return;
        var epoch = instance.viewEpoch;
        instance.artworkPending = null;
        instance.view.querySelector('.artworkConfirmDialog').close();
        instance.artworkBusy = true;
        instance.artworkInstalling = true;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        refreshControls(instance, instance.refreshAvailable);
        var statusConfirmed = false;
        instance.view.querySelector('.artworkUpload').disabled = true;
        feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.ab5b63d101126982713d", 'Installing artwork pack...'));
        return ApiClient.ajax({ type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/Artwork/Install'),
            data: JSON.stringify({ Token: pending.Token, ApproveUnscanned: unscanned }) }).then(function (result) {
            if (epoch !== instance.viewEpoch) return;
            instance.artworkInstalled = result;
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), result.CleanupPending
                ? localizedText("inline.f3940c5ec77e858bff10", 'Pack installed successfully; server cleanup is pending.') : localizedText("inline.af67109945f4c8dbbacc", 'Pack installed successfully.'));
            return ApiClient.ajax({ type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/Status') })
                .then(function (status) {
                    if (epoch !== instance.viewEpoch) return;
                    renderRefresh(instance, status);
                    statusConfirmed = true;
                    var affected = (status.Categories || []).filter(function (category) {
                        return (result.AffectedCategories || []).includes(category.Category);
                    });
                    instance.artworkAffected = affected.map(function (category) { return category.Category; });
                    instance.view.querySelector('.artworkRefreshNow').disabled = !affected.length;
                    feedbackMessage(instance.view.querySelector('.artworkRefreshText'), affected.length
                        ? formatMessage('artworkAffected', { categories: affected.map(function (category) { return categoryLabel(category.Name); }).join(', ') })
                        : localizedText("inline.2c210d9ef42a4953eec3", 'No enabled categories are affected.'));
                }, function () {
                    if (epoch !== instance.viewEpoch) return;
                    instance.artworkAffected = null;
                    instance.view.querySelector('.artworkRefreshNow').disabled = true;
                    feedbackMessage(instance.view.querySelector('.artworkRefreshText'), localizedText("inline.4057687bfbe0615b4e18", 'Could not load affected categories. Refresh status must be available before starting.'), true);
                }).then(function () {
                    if (epoch === instance.viewEpoch) instance.view.querySelector('.artworkRefreshDialog').showModal();
                });
        }, function (error) {
            if (epoch === instance.viewEpoch)
                feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), formatMessage('artworkConfirmError', { error: artworkError(error) }), true);
        }).then(function () {
            instance.artworkBusy = false;
            instance.artworkInstalling = false;
            if (instance.refreshVisible) {
                if (epoch !== instance.viewEpoch)
                    feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.37867ade072157f4789a", 'Artwork operation finished while the page was away. Check the pack status.'));
                refreshControls(instance, statusConfirmed && epoch === instance.viewEpoch);
                if (!statusConfirmed || epoch !== instance.viewEpoch) pollStatus(instance, instance.viewEpoch);
            }
        });
    }

    function refreshArtwork(instance) {
        var epoch = instance.viewEpoch;
        var affected = instance.artworkAffected;
        instance.view.querySelector('.artworkRefreshDialog').close();
        if (!affected) {
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), localizedText("inline.779a6c92ea0e23fc3fb8", 'Pack installed, but artwork status is unavailable. Check the settings page and try again.'), true);
            return;
        }
        if (!affected.length) return;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        instance.artworkBusy = true;
        instance.artworkApplying = true;
        instance.artworkOperation = true;
        clearTimeout(instance.artworkTimer);
        refreshControls(instance, instance.refreshAvailable);
        feedbackMessage(instance.view.querySelector('.artworkUploadMessage'),
            localizedText("inline.3b741e8eb0f46abcf6a1", 'Applying artwork to existing library folders...'));
        var categories = affected.slice();
        return ApiClient.ajax({ type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/Artwork/Refresh'),
            data: JSON.stringify({ Categories: categories }) }).then(function (result) {
            if (epoch !== instance.viewEpoch) return;
            var completed = result && result.Categories || categories;
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'),
                formatMessage('artworkRefreshSuccess', { categories: completed.map(function (key) {
                    return refreshName(instance.refreshStatus || {}, key);
                }).join(', ') }));
        }, function (error) {
            if (epoch !== instance.viewEpoch) return;
            var text = formatMessage('artworkRefreshFailed', { categories: categories.map(function (key) {
                return refreshName(instance.refreshStatus || {}, key);
            }).join(', ') }) + ' ' + artworkError(error);
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), text, true);
        }).then(function () {
            if (!instance.refreshVisible) return;
            return ApiClient.ajax({ type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/Status') })
                .then(function (status) {
                    if (epoch === instance.viewEpoch) renderRefresh(instance, status);
                }, function () { });
        }).then(function () {
            instance.artworkBusy = false;
            instance.artworkApplying = false;
            instance.artworkOperation = null;
            clearTimeout(instance.artworkTimer);
            if (instance.refreshVisible) {
                refreshControls(instance, instance.refreshAvailable);
                pollStatus(instance, instance.viewEpoch);
            }
        });
    }

    function renderRefresh(instance, status, lockStatusCurrent) {
        instance.refreshBusy = !!status.Busy;
        var diagnostics = instance.diagnostics;
        if (diagnostics && diagnosticsCurrent(instance, diagnostics)) {
            var signature = JSON.stringify([status.RunId, status.State, status.Busy, status.StartedUtc, status.Category]);
            if (diagnostics.refreshSignature !== null && diagnostics.refreshSignature !== signature)
                diagnosticsLoad(instance);
            diagnostics.refreshSignature = signature;
        }
        var version = instance.view.querySelector('.tuneInPluginVersion');
        if (version && status.PluginVersion) {
            version.textContent = formatMessage('pluginVersion', { version: status.PluginVersion });
            version.hidden = false;
        }
        if (typeof status.PlaybackConnectionPinningAvailable === 'boolean') {
            var playbackWarning = instance.view.querySelector('.playbackSecurityWarning');
            var blocked = !status.PlaybackConnectionPinningAvailable;
            feedbackMessage(playbackWarning, blocked
                ? localizedText("inline.1b0403e6130d3020d2f2", 'TuneIn blocked playback because secure connection pinning could not be initialized. Update Emby Server or contact the TuneIn plugin maintainer.')
                : '', blocked);
            playbackWarning.hidden = !blocked;
        }
        renderArtworkPacks(instance, status);
        var refreshRequired = status.HasCompleteBaseline === false || !!status.RecoveryCategory || !!status.DirtyCategory ||
            status.State === 'NeverRun' && status.HasRefreshBeenStarted === false && !status.StartedUtc;
        if (instance.refreshDefaultPending) {
            instance.refreshDefaultPending = false;
            instance.refreshSection.open = instance.refreshBusy || refreshRequired;
        }
        var outcomes = (status.Categories || []).map(function (category) {
            return categoryStatusOutcome(status, category, category.State);
        });
        var overall = categoryOutcome(status.State);
        if (overall === 'Error' || outcomes.includes('Error')) overall = 'Error';
        else if (overall === 'Partial' || outcomes.includes('Partial')) overall = 'Partial';
        else if (overall === 'NeedsRefresh' || outcomes.includes('NeedsRefresh')) overall = 'NeedsRefresh';
        else if (overall === 'Limited' || outcomes.includes('Limited')) overall = 'Limited';
        else if (!status.Busy && /^(Completed|NeverRun)$/.test(status.State) &&
            outcomes.length && outcomes.every(function (outcome) { return outcome === 'Completed'; })) overall = 'Completed';
        else overall = '';
        // Reaching a configured discovery limit completes per design, so it shares the success color.
        setRefreshOutcome(instance, overall === 'Limited' ? 'Completed' : overall, overall === 'Error' ? localizedText("inline.ca00fccfb408989eddc4", 'error')
            : overall === 'Limited' ? localizedText("inline.727dc1d9515203a321c5", 'successful (limited by discovery settings)')
            : overall === 'Partial' ? localizedText("inline.9834a14ab9bcaa0f6a8d", 'partial') : overall === 'NeedsRefresh' ? localizedText("inline.9052ebfdf716f129dd7f", 'refresh needed')
            : overall === 'Completed' ? localizedText("inline.2430e09ec2ec28450fe5", 'successful')
            : localizedText("inline.055c375d05f7ffe3dfc1", 'not all categories confirmed successful'), instance.refreshBusy);
        instance.view.querySelector('.refreshIndicator').hidden = !instance.refreshBusy;
        renderCleanup(instance, status.Cleanup);
        instance.maintenanceBusy = status.MaintenanceBusy === true;
        if (lockStatusCurrent !== false && !instance.lockChanging && !instance.saving && !instance.openingLock && !instance.openLockFailed) {
            instance.settingsLocked = typeof status.SettingsLocked === 'boolean' ? status.SettingsLocked : undefined;
            instance.lockError = typeof instance.settingsLocked === 'boolean' ? '' : 'lockReadFailed';
        }
        var previousStatus = instance.refreshStatus;
        instance.refreshStatus = status;
        renderOptionalChecks(instance, status);
        renderCatalogRefreshPrompt(instance);
        renderReadiness(instance);
        var category = categoryName(status.Category);
        var elapsed = formatDuration(elapsedSeconds(status));
        var progressAge = formatDuration(progressAgeSeconds(status));
        var pages = typeof status.CatalogPagesCached === 'number' ? formattedNumber(status.CatalogPagesCached) : null;
        var summary = [];
        var heading = status.State && status.State !== 'NeverRun' ? [statusLabel(status.State)] : [];
        if (status.Busy && status.Phase) heading.push(statusLabel(status.Phase));
        if (status.Busy && category) heading.push(category);
        else if (category) summary.push(category);
        instance.view.querySelector('.refreshSummaryState').textContent = heading.length ? ' - ' + heading.join(' - ') : '';
        if (status.Busy && status.Phase === 'Importing' && status.ImportFoldersTotal)
            summary.push(formatMessage('folders', { served: formattedNumber(status.ImportFoldersServed), total: formattedNumber(status.ImportFoldersTotal) }, status.ImportFoldersTotal));
        else if (status.Busy && status.Phase === 'Discovering' && pages != null)
            summary.push(formatMessage('pages', { count: pages }, status.CatalogPagesCached));
        if (status.Busy && progressAge) summary.push(formatMessage('progressAgo', { duration: progressAge }));
        else if (!status.Busy && elapsed) summary.push(formatMessage('elapsed', { duration: elapsed }));
        var summaryDetails = instance.view.querySelector('.refreshSummaryDetails');
        summaryDetails.textContent = summary.length ? ' - ' + summary.join(' - ') : '';
        if (status.Busy && summary.length) summaryDetails.setAttribute('tabindex', '0');
        else summaryDetails.removeAttribute('tabindex');

        var description = status.State === 'NeverRun' ? localizedText("inline.d7ac61bc85dba7788671", 'No Control Panel refresh has run.') :
            [statusLabel(status.State), status.Phase !== status.State ? statusLabel(status.Phase) : null, category].filter(Boolean).join(' - ');
        if (status.ActiveRequest && status.ActiveRequest !== status.Category)
            description += formatMessage('requested', { category: refreshName(status, status.ActiveRequest) });
        if (status.AutomaticRetry && status.AutomaticRetryLimit)
            description += formatMessage(status.AutomaticRetryReason === 'interruption' ? 'automaticRetryInterrupted' : 'automaticRetryTimedOut', {
                attempt: formattedNumber(status.AutomaticRetry), limit: formattedNumber(status.AutomaticRetryLimit),
                phase: status.AutomaticRetryPhase === 'import' ? 'import' : 'discovery'
            });
        if (status.Busy && status.Activity) description += '. ' + activityLabel(status.Activity);
        var work = '-';
        if (status.Busy && status.Phase === 'Importing' && status.ImportFoldersTotal)
            work = formatMessage('foldersServed', { served: formattedNumber(status.ImportFoldersServed), total: formattedNumber(status.ImportFoldersTotal) }, status.ImportFoldersTotal);
        else if (status.Busy && status.Phase === 'Discovering' && pages != null) {
            work = formatMessage('catalogPages', { count: pages }, status.CatalogPagesCached);
            if (status.CategoriesTotal)
                work += '\n' + formatMessage('categoriesChecked', { checked: formattedNumber(status.CategoriesCompleted), total: formattedNumber(status.CategoriesTotal) }, status.CategoriesTotal);
        }
        else if (status.CategoriesTotal)
            work = formatMessage('categoriesChecked', { checked: formattedNumber(status.CategoriesCompleted), total: formattedNumber(status.CategoriesTotal) }, status.CategoriesTotal);
        instance.view.querySelector('.refreshElapsed').textContent = elapsed || '-';
        instance.view.querySelector('.refreshWork').textContent = work;
        instance.view.querySelector('.refreshLastProgress').textContent = progressAge
            ? formatMessage('ago', { duration: progressAge }) : status.LastProgressUtc ? localizedText("inline.7804f7a79a9eee323b6e", 'Finished') : '-';

        var contents = status.ImportProgress;
        var contentsText = instance.view.querySelector('.refreshImportContents');
        contentsText.hidden = !contents;
        contentsText.textContent = contents
            ? formatMessage('importContents', {
                stationsServed: formattedNumber(contents.StationEntriesServed), stationsTotal: formattedNumber(contents.StationEntriesTotal),
                foldersServed: formattedNumber(contents.SubfolderEntriesServed), foldersTotal: formattedNumber(contents.SubfolderEntriesTotal),
                stationsPending: formattedNumber(contents.StationEntriesTotal - contents.StationEntriesServed),
                foldersPending: formattedNumber(contents.SubfolderEntriesTotal - contents.SubfolderEntriesServed) })
                + (typeof contents.LastFolderStationEntries === 'number'
                    ? formatMessage('importLastFolder', { stations: formattedNumber(contents.LastFolderStationEntries),
                        folders: formattedNumber(contents.LastFolderSubfolderEntries) }) : '')
                + messages.importWarning
            : '';
        var pending = contents && contents.PendingFolders;
        var pendingText = instance.view.querySelector('.refreshPendingFolderText');
        pendingText.textContent = (pending || []).map(function (folder) {
            return formatMessage('pendingFolder', { reference: folder.Reference, path: folder.Path,
                stations: formattedNumber(folder.StationEntries), folders: formattedNumber(folder.SubfolderEntries) });
        }).join('\n');
        if (contents && contents.PendingFoldersOmitted)
            pendingText.textContent += '\n' + formatMessage('pendingOmitted', { count: formattedNumber(contents.PendingFoldersOmitted) });
        instance.view.querySelector('.refreshPendingFolders').hidden =
            !pending || !pending.length && !contents.PendingFoldersOmitted;

        var diagnostics = [];
        if (typeof status.RequestsStarted === 'number' || typeof status.RequestsCompleted === 'number') {
            diagnostics.push(formatMessage('providerRequests', { started: formattedNumber(status.RequestsStarted || 0),
                completed: formattedNumber(status.RequestsCompleted || 0) }));
        }
        if (typeof status.CacheHits === 'number') diagnostics.push(formatMessage('cacheHits', { count: formattedNumber(status.CacheHits) }, status.CacheHits));
        if (typeof status.ActiveRequests === 'number')
            diagnostics.push(formatMessage('activeRequests', { count: formattedNumber(status.ActiveRequests) }, status.ActiveRequests));
        if (typeof status.RateLimitRetries === 'number') diagnostics.push(formatMessage('rateLimitRetries', { count: formattedNumber(status.RateLimitRetries) }, status.RateLimitRetries));
        if (status.ImportTimeouts)
            diagnostics.push(formatMessage('importTimeouts', { count: formattedNumber(status.ImportTimeouts) })
                + ((status.State === 'Completed' || status.State === 'Partial') && !status.ImportMayHavePartiallyApplied
                    ? messages.recovered : ''));
        if (typeof status.PartialImportAllowed === 'boolean')
            diagnostics.push(status.PartialImportAllowed ? messages.partialImportAllowed : messages.partialImportOff);
        if (status.Resumed) {
            var checkpoint = status.DiscoveryCheckpointUtc ? new Date(status.DiscoveryCheckpointUtc) : null;
            diagnostics.push(checkpoint && !isNaN(checkpoint.getTime())
                ? formatMessage('resumedCheckpoint', { time: checkpoint.toLocaleTimeString(activeLocalization ? activeLocalization.locale : undefined) }) : messages.resumed);
        }
        if (status.CategoriesSkipped) diagnostics.push(formatMessage('categoriesSkipped', { count: formattedNumber(status.CategoriesSkipped) }, status.CategoriesSkipped));
        if (status.SkippedBrowseLinks) {
            description += formatMessage('skippedLinks', { count: formattedNumber(status.SkippedBrowseLinks) }, status.SkippedBrowseLinks);
            if (status.State === 'Partial' && status.PartialImportAllowed === false
                && status.Phase === 'Discovery incomplete; existing library left unchanged')
                description += localizedText("inline.9f07d4547f94d93c3336", '. To apply valid results, enable "Import Valid Results when catalog entries are skipped" in Settings, save, then refresh again');
            diagnostics.push(formatMessage('skippedLinkDiagnostics', { count: formattedNumber(status.SkippedBrowseLinks) })
                + (status.SkippedBrowseLinkDetails ? ' (' + status.SkippedBrowseLinkDetails + ')' : ''));
        }
        var diagnosticText = instance.view.querySelector('.refreshDiagnosticsText');
        diagnosticText.textContent = diagnostics.join('; ');
        diagnosticText.hidden = !diagnostics.length;
        instance.view.querySelector('#tuneInReportHint').hidden = !hasRefreshReport(status) || status.Busy;
        if (status.LastHttpStatus === 429 && status.State === 'Completed')
            description += localizedText("inline.ca13f71a6f7c8d92bc8d", '. TuneIn temporarily limited request speed (HTTP 429 Too Many Requests); the plugin waited, retried and finished normally');
        else if (status.LastHttpStatus) {
            var label = httpStatusLabel(status.LastHttpStatus);
            description += formatMessage('httpResult', { code: status.LastHttpStatus, reason: label });
        }
        else if (status.ErrorCode) description += '. ' + status.ErrorCode;
        if (status.ImportMayHavePartiallyApplied && status.Phase !== 'Importing')
            description += localizedText("inline.30a0297564bf59820396", '. An interrupted import may have changed Emby metadata.');
        var storedLibrarySummary = !status.Busy ? (status.Categories || []).map(function (item) {
            var label = storedLibraryLabel(item.StoredLibraryVerification);
            return label ? categoryLabel(item.Name) + ': ' + label : null;
        }).filter(Boolean).join('. ') : '';
        if (storedLibrarySummary) description += '. ' + storedLibrarySummary;
        feedbackMessage(instance.view.querySelector('.refreshStatus'), description, categoryOutcome(status.State) === 'Error');
        var urgentActivity = status.Activity && /deadline reached/i.test(status.Activity) ? status.Activity : null;
        var announcementKey = JSON.stringify([status.State, status.Phase, status.Category, status.LastHttpStatus,
            status.ErrorCode, status.ImportMayHavePartiallyApplied, urgentActivity, storedLibrarySummary]);
        if (instance.refreshAnnouncementKey !== announcementKey) {
            instance.refreshAnnouncementKey = announcementKey;
            var announcement = status.State === 'NeverRun' ? localizedText("inline.d7ac61bc85dba7788671", 'No Control Panel refresh has run.') :
                [statusLabel(status.State), status.Phase !== status.State ? statusLabel(status.Phase) : null, category].filter(Boolean).join(' - ');
            if (urgentActivity) announcement += '. ' + activityLabel(urgentActivity);
            if (status.LastHttpStatus) announcement += formatMessage('httpResult', {
                code: status.LastHttpStatus, reason: httpStatusLabel(status.LastHttpStatus)
            });
            else if (status.ErrorCode) announcement += '. ' + status.ErrorCode;
            if (status.ImportMayHavePartiallyApplied && status.Phase !== 'Importing')
                announcement += localizedText("inline.30a0297564bf59820396", '. An interrupted import may have changed Emby metadata.');
            if (storedLibrarySummary) announcement += '. ' + storedLibrarySummary;
            instance.view.querySelector('.refreshAnnouncement').textContent = announcement;
        }
        var queued = status.QueuedRequests || [];
        var queueNote = instance.view.querySelector('.refreshQueueNote');
        queueNote.hidden = !queued.length;
        queueNote.textContent = queued.length ?
            formatMessage('queue', { count: formattedNumber(queued.length), categories: queued.map(function (key) {
                return refreshName(status, key);
            }).join(', ') }) : '';
        if (!hasRefreshReport(status) || status.Busy || !previousStatus || status.FinishedUtc !== previousStatus.FinishedUtc) {
            instance.view.querySelector('.refreshFailureLog').textContent = '';
            instance.view.querySelector('.refreshFailureLog').hidden = true;
            instance.view.querySelector('.refreshLogMessage').textContent = '';
            clearResponsePreview(instance);
        }
        if (instance.refreshSection.open) renderCategoryRefresh(instance, status);
        refreshControls(instance, true);
    }

    function renderCategoryRefresh(instance, status) {
        var list = instance.view.querySelector('.tuneInRefreshCategories');
        var categories = (status.Categories || []).slice().sort(function (a, b) {
            var left = refreshCategoryOrder.indexOf(a.Category);
            var right = refreshCategoryOrder.indexOf(b.Category);
            return (left < 0 ? refreshCategoryOrder.length : left) -
                (right < 0 ? refreshCategoryOrder.length : right);
        });
        var note = '';
        if (!categories.length) note = localizedText("inline.7e870920b4564a58f0ad", 'No categories are enabled in the saved browsing settings.');
        else if (status.ChannelRegistered === false)
            note = localizedText("inline.e755d5c278534c249bd8", 'TuneIn channel not registered yet. Restart Emby and check that the plugin is installed.');
        else if (categories.length > 1 && status.HasCompleteBaseline === false)
            note = localizedText("inline.6530b23ae5ab2b0f848b", 'Run Refresh all enabled categories to complete the initial baseline before refreshing a single category.');
        if (!status.Busy && (status.RecoveryDebts || []).length) {
            var debts = status.RecoveryDebts;
            var names = new Set();
            note += (note ? ' ' : '') + formatMessage('recoveryRecords', { count: debts.length });
            if (debts.some(function (debt) { return !debt.ImportWasScoped && (debt.AffectedCategories || []).length; }))
                note += (note ? ' ' : '') + messages.resultUnscoped;
            if (debts.some(function (debt) { return !debt.ImportWasScoped && !(debt.AffectedCategories || []).length; }))
                note += (note ? ' ' : '') + messages.recoveryUnknownScope;
            var affected = Array.from(new Set(debts.filter(function (debt) { return !debt.ImportWasScoped; })
                .reduce(function (all, debt) { return all.concat(debt.AffectedCategories || []); }, [])));
            if (affected.length)
                note += (note ? ' ' : '') + formatMessage('recoveryAffected', {
                    categories: affected.map(categoryName).join(', ')
                });
            affected.forEach(function (category) {
                if (!categories.some(function (item) { return item.Category === category; })) {
                    names.add(category);
                    note += (note ? ' ' : '') + formatMessage('recoveryDisabled', { category: categoryName(category) });
                }
            });
            debts.forEach(function (debt) {
                if (names.has(debt.Category)) return;
                names.add(debt.Category);
                var name = categoryLabel(debt.Name || debt.Category);
                var message = debt.CategoryEnabled
                    ? (debt.ImportWasScoped ? formatMessage('resultCategory', { category: name }) : '')
                    : formatMessage('recoveryDisabled', { category: name });
                if (message) note += (note ? ' ' : '') + message;
            });
        }
        else if (status.DirtyCategory && !status.Busy) {
            var dirty = categories.find(function (category) { return category.Category === status.DirtyCategory; });
            if (!status.DirtyImportWasScoped) note += (note ? ' ' : '') + messages.resultUnscoped;
            else if (dirty) note += (note ? ' ' : '') + formatMessage('resultCategory', { category: categoryLabel(dirty.Name) });
        }
        if (status.HasUnassociatedRecovery && !status.Busy)
            note += (note ? ' ' : '') + messages.recoveryUnassociated;
        if (status.IdentityStateUnavailable)
            note += (note ? ' ' : '') + localizedText('recovery.stateUnavailable', 'TuneIn cannot read its refresh state. Catalog operations are blocked. Preserve the state files, restore a matching backup, and restart Emby. Contact the maintainer if no matching backup is available.');
        if (status.ConfigurationChangeInterrupted && !status.Busy)
            note += (note ? ' ' : '') + messages.identityMigrationInterrupted;
        else if (status.RecoveryConfigurationMismatch && !status.Busy)
            note += (note ? ' ' : '') + messages.recoveryConfigurationMismatch;
        if (!status.Busy && (status.RecoveryDebts || []).length)
            note += (note ? ' ' : '') + messages.recoveryImportNote;
        if (status.ScheduleWaitingForRecovery && !status.Busy)
            note += (note ? ' ' : '') + messages.scheduleWaitingForRecovery;
        instance.view.querySelector('.refreshCategoryNote').textContent = note;
        var records = status.RecoveryDebts || [];
        var preview = instance.view.querySelector('.recoveryPreview');
        var previewList = instance.view.querySelector('.recoveryPreviewList');
        preview.hidden = status.Busy || (!records.length && !status.HasUnassociatedRecovery);
        instance.view.querySelector('.recoveryPreviewSummary').textContent =
            formatMessage('recoveryRecords', { count: records.length });
        previewList.textContent = '';
        records.forEach(function (debt) {
            var item = document.createElement('li');
            var name = categoryLabel(debt.Name || debt.Category);
            var affected = debt.AffectedCategories || [];
            var text = debt.ImportWasScoped ? formatMessage('resultCategory', { category: name }) :
                affected.length ? messages.resultUnscoped + ' ' + formatMessage('recoveryAffected', {
                    categories: affected.map(categoryName).join(', ')
                }) : messages.recoveryUnknownScope;
            var disabled = affected.filter(function (category) {
                return !categories.some(function (item) { return item.Category === category; });
            });
            if (!debt.CategoryEnabled && !disabled.includes(debt.Category)) disabled.push(debt.Category);
            disabled.forEach(function (category) {
                text += ' ' + formatMessage('recoveryDisabled', { category: categoryName(category) });
            });
            item.textContent = text;
            previewList.appendChild(item);
        });
        if (status.HasUnassociatedRecovery) {
            var unassociated = document.createElement('li');
            unassociated.textContent = messages.recoveryUnassociated;
            previewList.appendChild(unassociated);
        }
        var rows = instance.refreshCategoryRows;
        if (Array.from(rows.keys()).join(',') !== categories.map(function (item) { return item.Category; }).join(',')) {
            instance.channelScheduleChecks.forEach(function (check, category) {
                instance.channelScheduleErrors.add(category);
            });
            instance.channelScheduleChecks.clear();
            renderScheduleCheck(instance);
            rows.clear();
            list.textContent = '';
            categories.forEach(function (item) {
                var row = document.createElement('li');
                var header = document.createElement('div');
                header.className = 'tuneInRefreshCategoryHeader';
                var caption = document.createElement('span');
                caption.className = 'tuneInRefreshCategoryCaption';
                var captionText = document.createElement('span');
                var lastRefresh = document.createElement('span');
                lastRefresh.className = 'tuneInRefreshCategoryLastRefresh';
                var indicator = document.createElement('span');
                indicator.className = 'tuneInActivity';
                indicator.hidden = true;
                caption.appendChild(captionText);
                caption.appendChild(indicator);
                var control = button('Refresh', function () { return doRefresh(instance, 'Start', item.Category); });
                control.setAttribute('aria-label', formatMessage('refreshCategory', { category: categoryLabel(item.Name) }));
                var actions = document.createElement('div');
                actions.className = 'tuneInRefreshCategoryActions';
                var counts = document.createElement('dl');
                counts.className = 'tuneInStationCounts';
                counts.setAttribute('aria-label', formatMessage('categoryCounts', { category: categoryLabel(item.Name) }));
                var countValues = {};
                [['available', 'Latest discovery (filtered)'], ['emby', 'In Emby'], ['missing', 'Not in latest discovery']]
                    .forEach(function (metric) {
                        var group = document.createElement('div');
                        var label = document.createElement('dt');
                        label.textContent = displayText(metric[1]);
                        var value = document.createElement('dd');
                        group.appendChild(label);
                        group.appendChild(value);
                        counts.appendChild(group);
                        countValues[metric[0]] = value;
                    });
                var schedule = document.createElement('select');
                schedule.setAttribute('is', 'emby-select');
                schedule.setAttribute('aria-label', formatMessage('categoryInterval', { category: categoryLabel(item.Name) }));
                [['0', 'Schedule: Off'], ['6', 'Every 6 hours'], ['12', 'Every 12 hours'],
                    ['24', 'Daily'], ['168', 'Weekly'], ['720', 'Every 30 days']].forEach(function (choice) {
                    var option = document.createElement('option');
                    option.value = choice[0];
                    option.textContent = displayText(choice[1]);
                    schedule.appendChild(option);
                });
                schedule.value = String(instance.refreshSchedules.get(item.Category) || 0);
                schedule.addEventListener('change', function () {
                    if (editingBlocked(instance) || !browsingSelected(instance)) return;
                    var previous = instance.refreshSchedules.get(item.Category) || 0;
                    instance.refreshSchedules.set(item.Category, Number(schedule.value));
                    instance.channelScheduleChecks.delete(item.Category);
                    instance.channelScheduleErrors.delete(item.Category);
                    scheduleFeedback(instance, '.scheduleSaveStatus', '');
                    renderScheduleChanges(instance);
                    renderReadiness(instance);
                    if (Number(schedule.value) > 0)
                        return confirmChannelSchedule(instance, categoryLabel(item.Name), item.Category, schedule, previous);
                    renderScheduleCheck(instance);
                });
                header.appendChild(caption);
                header.appendChild(lastRefresh);
                row.appendChild(header);
                actions.appendChild(counts);
                actions.appendChild(control);
                actions.appendChild(schedule);
                row.appendChild(actions);
                list.appendChild(row);
                rows.set(item.Category, { row: row, caption: captionText, indicator: indicator,
                    lastRefresh: lastRefresh, control: control, schedule: schedule, counts: countValues });
            });
            $(list).trigger('create');
        }
        categories.forEach(function (item) {
            var active = status.Busy && status.State === 'Running' && !status.SharedImport && status.Category === item.Category;
            var state = !active && (status.QueuedRequests || []).includes(item.Category) ? 'Queued' : item.State;
            var row = rows.get(item.Category);
            var reconcile = !status.Busy && (status.RecoveryDebts || []).some(function (debt) {
                return debt.ImportWasScoped && debt.Category === item.Category;
            });
            row.control.textContent = reconcile ? messages.reconcileAction : displayText('Refresh');
            row.control.setAttribute('aria-label', formatMessage(reconcile ? 'reconcileCategory' : 'refreshCategory',
                { category: categoryLabel(item.Name) }));
            row.row.setAttribute('data-outcome', categoryStatusOutcome(status, item, state));
            row.row.setAttribute('data-refreshing', String(!!active));
            row.indicator.hidden = !active;
            var indicatorText = active ? displayText('Refreshing') : '';
            if (row.indicator.textContent !== indicatorText) row.indicator.textContent = indicatorText;
            var text = formatMessage('categoryStatus', { category: categoryLabel(item.Name), state: statusLabel(state) });
            if (item.LimitReason && /^Limited\b/.test(state)) text += ' - ' + limitReasonLabel(item.LimitReason, item.Limits);
            var observed = storedLibraryLabel(item.StoredLibraryVerification);
            if (observed) text += ' - ' + observed;
            if (recoveryAffectsCategory(status, item.Category))
                text = formatMessage('categoryNeedsReconciliation', { status: text });
            var metrics = item.StationCounts || {};
            if (item.Category === 'language' && state === 'Imported' && metrics.AvailableStations === 0 && !metrics.AvailablePartial)
                text = formatMessage('categoryNoLanguageStations', { status: text });
            var caption = rows.get(item.Category).caption;
            if (caption.textContent !== text) caption.textContent = text;
            var lastRefreshText = localizationText('lastRefreshDate', 'Last Refresh Date: {date}', {
                date: item.LastRefreshUtc ? localDate(item.LastRefreshUtc) : displayText('Not recorded')
            });
            var lastRefresh = rows.get(item.Category).lastRefresh;
            if (lastRefresh.textContent !== lastRefreshText) lastRefresh.textContent = lastRefreshText;
            var values = rows.get(item.Category).counts;
            function count(value) {
                return typeof value === 'number' && Number.isInteger(value) && value >= 0
                    ? formattedNumber(value) : displayText('Not checked');
            }
            var available = count(metrics.AvailableStations);
            values.available.textContent = metrics.AvailablePartial && typeof metrics.AvailableStations === 'number'
                ? formatMessage('countPartial', { count: available }) : available;
            var knownInventory = typeof metrics.EmbyStations === 'number'
                && Number.isInteger(metrics.EmbyStations) && metrics.EmbyStations >= 0;
            feedbackMessage(values.emby, metrics.EmbyCountError
                ? (knownInventory ? formatMessage('countLastKnown', { count: count(metrics.EmbyStations) }) : localizedText("inline.ca184496974204a0bd3f", 'Unavailable'))
                : count(metrics.EmbyStations), !!metrics.EmbyCountError);
            values.missing.textContent = metrics.AvailablePartial || metrics.EmbyCountError
                ? localizedText("inline.ca184496974204a0bd3f", 'Unavailable') : count(metrics.NotInLatestDiscovery);
            values.missing.setAttribute('title', localizedText("inline.9fd164933da23c4bb317", 'Emby stations absent from the latest complete comparable discovery. Unavailable for partial discoveries or failed inventory checks.'));
            values.available.setAttribute('title', metrics.AvailableCheckedUtc
                ? formatMessage(metrics.AvailablePartial ? 'discoveryCheckedPartial' : 'discoveryChecked',
                    { time: localDate(metrics.AvailableCheckedUtc) })
                : localizedText("inline.7de022220c7d42337ccd", 'Run a category refresh to count stations within the saved filters.'));
            var inventoryTime = metrics.EmbyCheckedUtc
                ? localDate(metrics.EmbyCheckedUtc) : null;
            var inventoryError = serverMessageText(metrics.EmbyCountError);
            values.emby.setAttribute('title', metrics.EmbyCountError
                ? (knownInventory && inventoryTime ? formatMessage('inventoryErrorWithTime', { time: inventoryTime, error: inventoryError })
                    : inventoryError)
                : inventoryTime ? formatMessage('inventoryChecked', { time: inventoryTime })
                : localizedText("inline.8de7c1ae585ab1b5571b", 'Run a category refresh to check Emby inventory.'));
        });
    }

    function backupInProgress(instance) {
        return instance.backupStarting || instance.backupState === 'Running' || instance.backupState === 'Busy';
    }

    function readBackup(instance, start) {
        if (!instance.refreshVisible || !instance.maintenanceSection.open) return;
        if (instance.backupRequest || (start && instance.view.querySelector('.backupStart').disabled)) return;
        var epoch = instance.viewEpoch;
        var request = {};
        instance.backupRequest = request;
        if (start) {
            instance.backupStarting = true;
            feedbackMessage(instance.view.querySelector('.backupStatus'), localizedText("inline.d759d30d97256b76e05a", 'Requesting Emby Server Backup...'));
            refreshControls(instance, instance.refreshAvailable);
        }
        return ApiClient.ajax({
            type: start ? 'POST' : 'GET', dataType: 'json',
            url: ApiClient.getUrl('TuneIn/Backup/' + (start ? 'Start' : 'Status'))
        }).then(function (status) {
            if (epoch !== instance.viewEpoch || instance.backupRequest !== request) return;
            instance.backupState = status.State;
            var backupMessages = {
                Ready: localizedText("inline.0ab146e224dc5afdac4d", 'No backup result is recorded. Run Backup Emby or verify a successful backup before cleanup.'),
                Unavailable: localizedText("inline.8c9c68379217cd5d66ba", 'Emby Server Backup is unavailable. Configure Backup & Restore with Emby Premiere, or verify another backup before cleanup.'),
                Running: localizedText("inline.66d40a2b46eaccdfd71a", 'Backup requested. Wait for Emby to report a successful result before cleanup.'),
                Busy: localizedText("inline.faffc7b46a5af4673108", 'Emby Server Backup is already active. Wait for it to finish before cleanup.'),
                Completed: localizedText("inline.060243ca7218d9a4a2c7", 'Emby reported that its latest backup completed successfully.'),
                Failed: localizedText("inline.c8c531a4d71a03772382", 'The latest Emby backup did not complete successfully. Check Scheduled Tasks before cleanup.'),
                Unconfirmed: localizedText("inline.8146cb547d0939c9e8b7", 'Emby has not confirmed a new backup result. Check Scheduled Tasks before cleanup.')
            };
            var message = Object.prototype.hasOwnProperty.call(backupMessages, status.State) ? backupMessages[status.State] : null;
            var target = instance.view.querySelector('.backupStatus');
            var knownStatus = !!message;
            if (!message) message = formatMessage('unknownBackupStatus', { status: status.State || 'Unavailable' });
            feedbackMessage(target, message, !knownStatus || ['Ready', 'Unavailable', 'Failed', 'Unconfirmed'].indexOf(status.State) !== -1);
        }).catch(function () {
            if (epoch !== instance.viewEpoch || instance.backupRequest !== request) return;
            feedbackMessage(instance.view.querySelector('.backupStatus'),
                localizedText("inline.f3a5f33e0072ac07254d", 'Could not verify the Emby backup status. Check Scheduled Tasks before cleanup.'), true);
            // A failed start response does not prove that the server did not start the backup.
            if (start) instance.backupState = 'Running';
        }).finally(function () {
            if (instance.backupRequest !== request) return;
            instance.backupRequest = null;
            instance.backupStarting = false;
            if (epoch !== instance.viewEpoch) return;
            refreshControls(instance, instance.refreshAvailable);
            if (start) scheduleStatus(instance, epoch);
        });
    }

    function renderCleanup(instance, cleanup) {
        instance.cleanupBusy = !!cleanup && cleanup.State === 'Running';
        instance.view.querySelector('.maintenanceIndicator').hidden = !instance.cleanupBusy;
        var target = instance.view.querySelector('.cleanupStatus');
        var text = '';
        if (cleanup && cleanup.State !== 'Idle') {
            text = formatMessage('cleanupRemoved', { removed: formattedNumber(cleanup.Removed), total: formattedNumber(cleanup.Total) }, cleanup.Total);
            if (cleanup.Failed) text += ' ' + formatMessage('cleanupFailed', { count: formattedNumber(cleanup.Failed) }, cleanup.Failed);
            if (cleanup.Message) text += ' ' + serverMessageText(cleanup.Message);
        }
        feedbackMessage(target, text, !!cleanup && (cleanup.State === 'Failed' || cleanup.State === 'Error' || !!cleanup.Failed));
    }

    function clearCleanupPreview(instance) {
        instance.cleanupPreview = null;
        instance.view.querySelector('.cleanupConfirmation').hidden = true;
        instance.view.querySelector('.cleanupBackupVerified').checked = false;
    }

    function clearStationMatches(instance) {
        instance.cleanupStation = null;
        instance.stationSearchGeneration = (instance.stationSearchGeneration || 0) + 1;
        instance.stationSearching = false;
        instance.view.querySelector('.cleanupStationResults').textContent = '';
        feedbackMessage(instance.view.querySelector('.cleanupStationSearchStatus'), '');
    }

    function stationReferenceLike(text) {
        return /^\d+$/.test(text) || /^[0-9a-f]{8}-?([0-9a-f]{4}-?){3}[0-9a-f]{12}$/i.test(text) || /^https?:\/\//i.test(text);
    }

    function searchCleanupStations(instance) {
        var view = instance.view;
        var name = view.querySelector('.cleanupStationReference').value.trim();
        if (!instance.refreshVisible || !instance.maintenanceSection.open ||
            view.querySelector('.cleanupStationSearch').disabled) return;
        clearCleanupPreview(instance);
        clearStationMatches(instance);
        var epoch = instance.viewEpoch;
        var generation = instance.stationSearchGeneration;
        var status = view.querySelector('.cleanupStationSearchStatus');
        var results = view.querySelector('.cleanupStationResults');
        instance.stationSearching = true;
        feedbackMessage(status, localizedText("inline.bf10e5586b8962e24c9e", 'Searching TuneIn station entries...'));
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Cleanup/Stations', { Name: name })
        }).then(function (result) {
            if (epoch !== instance.viewEpoch || generation !== instance.stationSearchGeneration) return;
            var matches = result && result.Matches || [];
            feedbackMessage(status, !matches.length ? formatMessage('noMatches', { name: name })
                : (result.More ? formatMessage('firstMatches', { count: formattedNumber(matches.length) })
                    : formatMessage('countMatches', { count: formattedNumber(matches.length) }, matches.length)));
            var buttons = [];
            matches.forEach(function (match) {
                var listItem = document.createElement('div');
                listItem.setAttribute('role', 'listitem');
                var button = document.createElement('button');
                button.type = 'button';
                button.setAttribute('is', 'emby-button');
                button.setAttribute('aria-pressed', 'false');
                button.className = 'raised cleanupStationMatch';
                var title = document.createElement('span');
                title.textContent = match.Name;
                var where = document.createElement('span');
                where.className = 'cleanupStationMatchPath';
                where.textContent = match.Path;
                button.appendChild(title);
                button.appendChild(where);
                button.addEventListener('click', function () {
                    if (epoch !== instance.viewEpoch || generation !== instance.stationSearchGeneration || button.disabled) return;
                    clearCleanupPreview(instance);
                    instance.cleanupStation = match;
                    buttons.forEach(function (other) {
                        other.setAttribute('aria-pressed', other === button ? 'true' : 'false');
                    });
                    feedbackMessage(status, formatMessage('selectedStation', { name: match.Name, path: match.Path }));
                    refreshControls(instance, instance.refreshAvailable);
                });
                buttons.push(button);
                listItem.appendChild(button);
                results.appendChild(listItem);
            });
            $(results).trigger('create');
        }).catch(function () {
            if (epoch === instance.viewEpoch && generation === instance.stationSearchGeneration)
                feedbackMessage(status, localizedText("inline.b95e020e859590bd6c85", 'Could not search TuneIn station entries. Try again.'), true);
        }).finally(function () {
            if (epoch !== instance.viewEpoch || generation !== instance.stationSearchGeneration) return;
            instance.stationSearching = false;
            refreshControls(instance, instance.refreshAvailable);
        });
    }

    function doCleanup(instance, start) {
        var view = instance.view;
        var summary = view.querySelector('.maintenanceSummary');
        var button = view.querySelector(start ? '.cleanupConfirm' : '.cleanupPreview');
        if (!instance.refreshVisible || !summary.parentNode.open || button.disabled || (start && !instance.cleanupPreview)) return;
        var epoch = instance.viewEpoch;
        var preview = instance.cleanupPreview;
        clearCleanupPreview(instance);
        instance.cleanupAction = true;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        var error = view.querySelector('.cleanupError');
        error.textContent = '';
        feedbackMessage(view.querySelector('.cleanupStatus'), start ? localizedText("inline.abe929402a4a659613c4", 'Starting cleanup...') : localizedText("inline.f3e2eb6cb604e04c184f", 'Checking channel entries...'));
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'POST', dataType: 'json',
            url: ApiClient.getUrl('TuneIn/Cleanup/' + (start ? 'Start' : 'Preview')),
            contentType: 'application/json',
            data: JSON.stringify(start ? { Token: preview.Token }
                : view.querySelector('.cleanupScope').value === 'station'
                    ? { StationReference: instance.cleanupStation ? instance.cleanupStation.Id
                        : view.querySelector('.cleanupStationReference').value.trim() }
                    : { Category: view.querySelector('.cleanupScope').value })
        }).then(function (result) {
            if (epoch !== instance.viewEpoch) return;
            if (start) {
                clearStationMatches(instance);
                renderRefresh(instance, result);
                return;
            }
            if (!summary.parentNode.open) return;
            if (!result.Token) {
                error.textContent = serverMessageText(result.Message) || localizedText("inline.5c7c303de1200d7de894", 'Nothing to clean up.');
                return;
            }
            instance.cleanupPreview = result;
            var previewText;
            if (result.StationReference) previewText = formatMessage('deleteStation', {
                name: result.StationName, reference: result.StationReference, scope: categoryLabel(result.Scope)
            });
            else {
                var forms = messages.deleteEntries;
                var folderForm = messagePluralRules.select(result.Folders);
                var stationForm = messagePluralRules.select(result.Stations);
                var template = forms[folderForm + '_' + stationForm] || forms.other_other;
                previewText = interpolateMessage(template, {
                    folders: formattedNumber(result.Folders), stations: formattedNumber(result.Stations), scope: categoryLabel(result.Scope)
                });
            }
            view.querySelector('.cleanupPreviewText').textContent = previewText + (result.Message ? ' ' + serverMessageText(result.Message) : '');
            view.querySelector('.cleanupConfirm').textContent = result.StationReference ? localizedText("inline.e0fdbd770fcd8fcae1fe", 'Confirm delete station') : localizedText("inline.3c79af6ab91daeaf876c", 'Remove generated entries');
            feedbackMessage(view.querySelector('.cleanupStatus'), '');
            view.querySelector('.cleanupConfirmation').hidden = false;
        }).catch(function () {
            if (epoch === instance.viewEpoch) error.textContent = start
                ? localizedText("inline.d482d912ac70c453ef27", 'Could not confirm cleanup started. Check its status, then preview again if needed.')
                : localizedText("inline.9882879dcce62540656b", 'Could not preview cleanup. Wait for any refresh or settings changes to finish, then try again.');
        }).finally(function () {
            instance.cleanupAction = false;
            if (epoch === instance.viewEpoch) {
                refreshControls(instance, instance.refreshAvailable);
                if (instance.cleanupPreview) view.querySelector('.cleanupBack').focus();
                if (start && summary.parentNode.open) summary.focus();
            }
            if (instance.refreshVisible) pollStatus(instance, instance.viewEpoch);
        });
    }

    function stopCleanup(instance) {
        var view = instance.view;
        if (!instance.refreshVisible || !instance.maintenanceSection.open ||
            view.querySelector('.cleanupCancel').disabled) return;
        var epoch = instance.viewEpoch;
        instance.cleanupAction = true;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        view.querySelector('.cleanupError').textContent = '';
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'POST', dataType: 'json', url: ApiClient.getUrl('TuneIn/Cleanup/Cancel')
        }).then(function (status) {
            if (epoch === instance.viewEpoch) renderRefresh(instance, status);
        }).catch(function () {
            if (epoch === instance.viewEpoch)
                view.querySelector('.cleanupError').textContent =
                    localizedText("inline.024d88b5cf99b5a8449f", 'Could not confirm cleanup stopped. Check its status and try again.');
        }).finally(function () {
            instance.cleanupAction = false;
            if (epoch === instance.viewEpoch) refreshControls(instance, instance.refreshAvailable);
            if (instance.refreshVisible) pollStatus(instance, instance.viewEpoch);
        });
    }

    function refreshControls(instance, available) {
        var cannotStart = !available || !instance.config || !!instance.refreshAction || instance.saving ||
            maintenanceInProgress(instance) || instance.optionalSaving;
        var status = instance.refreshStatus;
        cannotStart = cannotStart || !!(status && (status.ChannelRegistered === false || status.RecoveryConfigurationMismatch || status.IdentityStateUnavailable));
        instance.refreshAvailable = available;
        var queued = status && status.QueuedRequests || [];
        function blocked(key) {
            return cannotStart || !status || status.QueueSlotsAvailable === 0 || status.Cancelling ||
                status.ActiveRequest === key || queued.includes(key);
        }
        instance.view.querySelector('.refreshStart').disabled = blocked('all') || !(status.Categories || []).length;
        instance.view.querySelector('.refreshCancel').disabled = !available || !instance.refreshBusy || !!instance.refreshAction;
        instance.view.querySelector('.refreshLogButton').disabled = !available || !hasRefreshReport(status)
            || status.Busy || !status.FinishedUtc || !!instance.refreshAction || !!instance.refreshLogAction;
        instance.view.querySelector('.refreshResponseButton').disabled = !available || !instance.config
            || !instance.config.CaptureCatalogErrorResponse || !status || status.Busy || !!instance.refreshResponseAction;
        instance.view.querySelector('.refreshResponseCompareButton').disabled =
            instance.view.querySelector('.refreshResponseButton').disabled
            || instance.view.querySelector('.refreshResponsePreview').hidden || !instance.refreshComparisonAvailable
            || !!instance.refreshComparisonAttempted;
        instance.refreshCategoryRows.forEach(function (row, category) {
            row.control.disabled = blocked(category) || !!(status && status.HasCompleteBaseline === false
                && (status.Categories || []).length > 1);
        });
        var cannotClean = !available || !!instance.refreshBusy || !!instance.refreshAction || !!instance.saving ||
            !!instance.lockChanging || !!maintenanceInProgress(instance) || !!instance.optionalSaving;
        cannotClean = cannotClean || !!(status && status.IdentityStateUnavailable);
        instance.view.querySelector('.backupStart').disabled = !available || !!instance.refreshBusy || !!instance.refreshAction ||
            !!instance.saving || !!instance.lockChanging || !!instance.optionalSaving || !!instance.maintenanceBusy ||
            !!instance.cleanupBusy || !!instance.cleanupAction || !!instance.artworkInstalling || !!instance.artworkApplying ||
            !!backupInProgress(instance) || !!instance.backupRequest || !instance.backupState || instance.backupState === 'Unavailable';
        cannotClean = cannotClean || !!backupInProgress(instance);
        instance.view.querySelector('.cleanupScope').disabled = cannotClean;
        var stationMode = instance.view.querySelector('.cleanupScope').value === 'station';
        instance.view.querySelector('.cleanupStationFields').hidden = !stationMode;
        instance.view.querySelector('.cleanupStationReference').disabled = cannotClean || !stationMode;
        var stationText = instance.view.querySelector('.cleanupStationReference').value.trim();
        instance.view.querySelector('.cleanupStationSearch').disabled = cannotClean || !stationMode ||
            !!instance.stationSearching || stationText.length < 2 || stationText.length > 100;
        instance.view.querySelector('.cleanupStationResults').childNodes.forEach(function (button) {
            button.disabled = cannotClean || !stationMode;
        });
        instance.view.querySelector('.cleanupPreview').disabled = cannotClean || !instance.view.querySelector('.cleanupScope').value ||
            (stationMode && !instance.cleanupStation && !stationReferenceLike(stationText));
        instance.view.querySelector('.cleanupCancel').disabled = !available || !instance.cleanupBusy ||
            !!instance.cleanupAction || !!(status && status.Cleanup && status.Cleanup.Cancelling);
        instance.view.querySelector('.cleanupConfirm').disabled = cannotClean || !instance.cleanupPreview ||
            !instance.view.querySelector('.cleanupBackupVerified').checked;
        editing(instance);
    }

    function hasRefreshReport(status) {
        return !!status && (status.ReportAvailable === true || status.State === 'Error');
    }

    function clearResponsePreview(instance) {
        clearTimeout(instance.refreshResponseTimer);
        var preview = instance.view.querySelector('.refreshResponsePreview');
        preview.textContent = '';
        preview.hidden = true;
        instance.refreshComparisonAttempted = false;
        instance.refreshComparisonAvailable = false;
        instance.view.querySelector('.refreshResponseCompareButton').disabled = true;
        instance.view.querySelector('.refreshResponseMessage').textContent = '';
    }

    function formatResponseDiagnostic(result) {
        function value(item) { return item == null ? 'not available' : String(item); }
        return 'HTTP ' + result.StatusCode + '\nRetry-After: ' + (result.RetryAfter || 'not available')
            + '\nRequest User-Agent: ' + (result.RequestUserAgent || 'unknown')
            + '\nRequest Accept: ' + (result.RequestAccept || 'unknown')
            + '\nConfigured HTTP version: ' + (result.ConfiguredHttpVersion || 'unknown')
            + '\nEffective HTTP version: ' + (result.EffectiveHttpVersion || 'unknown')
            + '\nProxy: ' + (result.ProxyConfiguration || 'unknown')
            + '\n403 retries used in refresh at capture: ' + value(result.ForbiddenRetriesUsed)
            + '\nReported server: ' + (result.ServerHint || 'not available')
            + '\nContent-Type: ' + (result.ContentType || 'not available')
            + '\nCharset: ' + (result.ContentCharset || 'not available')
            + '\nContent-Encoding: ' + (result.ContentEncoding || 'not available')
            + '\nContent-Length: ' + value(result.ContentLength)
            + '\nBody bytes read: ' + value(result.BodyBytesRead)
            + '\nRedaction removed all visible text: ' + value(result.RedactionRemovedAllText)
            + '\nCloudflare Ray ID: ' + (result.CloudflareRayId || 'not available')
            + '\nCloudflare mitigation: ' + (result.CloudflareMitigation || 'not available')
            + '\nBody: ' + result.BodyStatus + '\n\n' + (result.BodyPreview || '');
    }

    function retrieveResponsePreview(instance) {
        if (!instance.refreshVisible || instance.view.querySelector('.refreshResponseButton').disabled) return;
        var epoch = instance.viewEpoch;
        var finishedUtc = instance.refreshStatus && instance.refreshStatus.FinishedUtc;
        var action = {};
        instance.refreshResponseAction = action;
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/ResponseDiagnostics')
        }).then(function (result) {
            if (epoch !== instance.viewEpoch || !instance.refreshVisible || !instance.refreshStatus
                || !instance.config || !instance.config.CaptureCatalogErrorResponse
                || instance.refreshStatus.Busy || instance.refreshStatus.FinishedUtc !== finishedUtc) return;
            var expires = Date.parse(result.ExpiresUtc);
            if (!Number.isFinite(expires) || expires <= Date.now()) throw new Error('Response preview expired.');
            var preview = instance.view.querySelector('.refreshResponsePreview');
            preview.textContent = formatResponseDiagnostic(result);
            if (result.Comparison) preview.textContent += '\n\n--- Direct comparison ---\n' + formatResponseDiagnostic(result.Comparison);
            instance.refreshComparisonAvailable = result.ComparisonAvailable === true;
            preview.hidden = false;
            feedbackMessage(instance.view.querySelector('.refreshResponseMessage'), localizedText("inline.9cd93fa15059075d58f1", 'Review carefully before sharing.'));
            clearTimeout(instance.refreshResponseTimer);
            instance.refreshResponseTimer = setTimeout(function () { clearResponsePreview(instance); }, expires - Date.now());
        }).catch(function () {
            if (epoch === instance.viewEpoch && instance.refreshVisible)
                feedbackMessage(instance.view.querySelector('.refreshResponseMessage'), localizedText("inline.11112760ab8c3c8911d5", 'No recent response is available, or capture is disabled.'), true);
        }).then(function () {
            if (instance.refreshResponseAction === action) {
                instance.refreshResponseAction = null;
                if (epoch === instance.viewEpoch) refreshControls(instance, instance.refreshAvailable);
            }
        });
    }

    function compareResponse(instance) {
        if (!instance.refreshVisible || instance.view.querySelector('.refreshResponseCompareButton').disabled) return;
        var epoch = instance.viewEpoch;
        var finishedUtc = instance.refreshStatus && instance.refreshStatus.FinishedUtc;
        var action = {};
        instance.refreshComparisonAttempted = true;
        instance.refreshComparisonAvailable = false;
        instance.refreshResponseAction = action;
        feedbackMessage(instance.view.querySelector('.refreshResponseMessage'), localizedText("inline.9c7fc71db6f149a72c28", 'Sending one direct comparison request...'));
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'POST', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/ResponseDiagnostics/Compare')
        }).then(function (result) {
            if (epoch !== instance.viewEpoch || !instance.refreshVisible || !instance.refreshStatus
                || !instance.config || !instance.config.CaptureCatalogErrorResponse || instance.refreshStatus.Busy
                || instance.refreshStatus.FinishedUtc !== finishedUtc) return;
            var expires = Date.parse(result.ExpiresUtc);
            if (!Number.isFinite(expires) || expires <= Date.now()) throw new Error('Response preview expired.');
            var preview = instance.view.querySelector('.refreshResponsePreview');
            if (preview.hidden) return;
            preview.textContent += '\n\n--- Direct comparison ---\n' + formatResponseDiagnostic(result);
            feedbackMessage(instance.view.querySelector('.refreshResponseMessage'), localizedText("inline.28dfa5b955278e53a0cc", 'Review carefully before sharing. The two requests may differ.'));
            clearTimeout(instance.refreshResponseTimer);
            instance.refreshResponseTimer = setTimeout(function () { clearResponsePreview(instance); }, expires - Date.now());
        }).catch(function () {
            if (epoch === instance.viewEpoch && instance.refreshVisible)
                feedbackMessage(instance.view.querySelector('.refreshResponseMessage'), localizedText("inline.a90e02d911aa3d96e0a5", 'Comparison failed or the response expired; reproduce the failure to try again.'), true);
        }).then(function () {
            if (instance.refreshResponseAction === action) {
                instance.refreshResponseAction = null;
                if (epoch === instance.viewEpoch) refreshControls(instance, instance.refreshAvailable);
            }
        });
    }

    function retrieveRefreshLog(instance) {
        if (!instance.refreshVisible || instance.refreshLogAction || !instance.refreshAvailable) return;
        var control = instance.view.querySelector('.refreshLogButton');
        if (control.disabled) return;
        var epoch = instance.viewEpoch;
        var generation = instance.refreshGeneration || 0;
        var finishedUtc = instance.refreshStatus.FinishedUtc;
        var requestToken = {};
        instance.refreshLogAction = requestToken;
        feedbackMessage(instance.view.querySelector('.refreshLogMessage'), localizedText("inline.e53ad196d2f28b19ce19", 'Retrieving the latest refresh diagnostic report...'));
        refreshControls(instance, instance.refreshAvailable);
        return ApiClient.ajax({
            type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/Log')
        }).then(function (result) {
            if (epoch !== instance.viewEpoch || generation !== (instance.refreshGeneration || 0)
                || !instance.refreshVisible || !hasRefreshReport(instance.refreshStatus) || instance.refreshStatus.Busy
                || instance.refreshStatus.FinishedUtc !== finishedUtc || result.FinishedUtc !== finishedUtc) return;
            var report = instance.view.querySelector('.refreshFailureLog');
            report.textContent = result.Text || '';
            report.hidden = false;
            feedbackMessage(instance.view.querySelector('.refreshLogMessage'), result.Truncated
                ? localizedText("inline.08d44e211553d4393e3f", 'Refresh report retrieved; some details were omitted or truncated.')
                : localizedText("inline.35a9d475a75cf97bdbd2", 'Refresh report retrieved.'));
        }).catch(function () {
            if (epoch === instance.viewEpoch && generation === (instance.refreshGeneration || 0)
                && hasRefreshReport(instance.refreshStatus) && !instance.refreshStatus.Busy
                && instance.refreshStatus.FinishedUtc === finishedUtc)
                feedbackMessage(instance.view.querySelector('.refreshLogMessage'),
                    localizedText("inline.64180d986a0cf20c6e46", 'Could not retrieve the latest refresh report. Check refresh status and try again.'), true);
        }).then(function () {
            if (instance.refreshLogAction === requestToken) {
                instance.refreshLogAction = false;
                if (epoch === instance.viewEpoch) refreshControls(instance, instance.refreshAvailable);
            }
        });
    }

    function scheduleStatus(instance, epoch) {
        if (epoch !== instance.viewEpoch || !instance.refreshVisible) return;
        clearTimeout(instance.refreshTimer);
        instance.refreshTimer = setTimeout(function () { pollStatus(instance, epoch); },
            instance.refreshBusy || instance.cleanupBusy || backupInProgress(instance) ? 1500 : 10000);
    }

    function pollStatus(instance, epoch) {
        if (epoch !== instance.viewEpoch || !instance.refreshVisible) return;
        clearTimeout(instance.refreshTimer);
        readBackup(instance, false);
        if (instance.refreshAction || instance.lockChanging || instance.cleanupAction || instance.optionalSaving || instance.artworkInstalling)
            return scheduleStatus(instance, epoch);
        if (instance.refreshPoll) return instance.refreshPoll;
        var generation = instance.refreshGeneration || 0;
        var lockStatusCurrent = !instance.openingLock;
        instance.refreshPoll = ApiClient.ajax({
            type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Refresh/Status')
        }).then(function (status) {
            if (epoch === instance.viewEpoch && generation === (instance.refreshGeneration || 0)) renderRefresh(instance, status, lockStatusCurrent);
        }).catch(function () {
            if (epoch === instance.viewEpoch && generation === (instance.refreshGeneration || 0)) {
                instance.refreshStatus = null;
                instance.settingsLocked = undefined;
                renderOptionalChecks(instance, null);
                renderReadiness(instance);
                setRefreshOutcome(instance, '', localizedText("inline.180119be630b89597195", 'status unavailable'));
                instance.view.querySelector('.refreshIndicator').hidden = true;
                instance.refreshCategoryRows.forEach(function (row) {
                    row.row.setAttribute('data-refreshing', 'false');
                    row.indicator.hidden = true;
                    row.indicator.textContent = '';
                });
                feedbackMessage(instance.view.querySelector('.refreshStatus'), localizedText("inline.0e8938d75e1369bca353", 'Could not read refresh status. Retrying automatically.'), true);
                if (instance.refreshAnnouncementKey !== 'status-unavailable') {
                    instance.refreshAnnouncementKey = 'status-unavailable';
                    instance.view.querySelector('.refreshAnnouncement').textContent = localizedText("inline.0e8938d75e1369bca353", 'Could not read refresh status. Retrying automatically.');
                }
                instance.view.querySelector('.refreshCategoryNote').textContent = '';
                renderArtworkPacks(instance, null);
                if (!instance.openLockFailed)
                    instance.lockError = 'lockReadFailed';
                refreshControls(instance, false);
            }
        }).then(function () {
            instance.refreshPoll = null;
            if (epoch !== instance.viewEpoch || generation !== (instance.refreshGeneration || 0)) {
                if (!instance.refreshAction) pollStatus(instance, instance.viewEpoch);
            } else scheduleStatus(instance, epoch);
        });
        return instance.refreshPoll;
    }

    function refreshName(status, key) {
        var category = (status.Categories || []).find(function (item) { return item.Category === key; });
        return category ? categoryLabel(category.Name) : key === 'all' ? localizedText("inline.b64a83d75d2d3378858a", 'All enabled categories') : key;
    }

    function showRecoveryChoice(instance, status, category) {
        var dialog = instance.view.querySelector('.tuneInRefreshRecoveryDialog');
        var previous = refreshName(status, status.RecoveryCategory);
        var requested = refreshName(status, category);
        instance.refreshRecovery = { category: category, id: status.RecoveryId };
        instance.view.querySelector('.refreshRecoveryText').textContent =
            formatMessage('recoveryChoice', { previous: previous, requested: requested }) +
            (status.DirtyCategory ? localizedText("inline.2ec3e763fcdc6951f29b", ' Emby still needs a complete catalog import to repair the interruption.') : '');
        if (!dialog.open) dialog.showModal();
    }

    function doRefresh(instance, action, category, recovery) {
        if (!instance.refreshVisible || !instance.refreshSection.open || instance.refreshAction || !instance.refreshAvailable) return;
        var row = category ? instance.refreshCategoryRows.get(category) : null;
        var control = action === 'Cancel' ? instance.view.querySelector('.refreshCancel') :
            category ? row && row.control : instance.view.querySelector('.refreshStart');
        if (!control || control.disabled) return;
        var diagnosticStarted = Date.now();
        diagnosticsDashboardEvent(instance, 'refresh', 'started', diagnosticStarted);
        var epoch = instance.viewEpoch;
        instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
        instance.refreshAction = true;
        instance.view.querySelector('.refreshFailureLog').textContent = '';
        instance.view.querySelector('.refreshFailureLog').hidden = true;
        instance.view.querySelector('.refreshLogMessage').textContent = '';
        refreshControls(instance, false);
        instance.view.querySelector('.refreshError').textContent = '';
        var params = category ? { Category: category } : undefined;
        if (recovery) {
            params.ExpectedRecoveryId = recovery.id;
            params.ResumeFirst = recovery.resume;
        }
        return ApiClient.ajax({
            type: 'POST', dataType: 'json',
            url: ApiClient.getUrl('TuneIn/Refresh/' + action, params)
        })
            .then(function (status) {
                diagnosticsDashboardEvent(instance, 'refresh', 'completed', diagnosticStarted);
                if (epoch === instance.viewEpoch) {
                    renderRefresh(instance, status);
                    if (status.RecoveryChoiceRequired && instance.refreshSection.open)
                        showRecoveryChoice(instance, status, category);
                }
                return status;
            }).catch(function () {
                diagnosticsDashboardEvent(instance, 'refresh', 'failed', diagnosticStarted);
                if (epoch === instance.viewEpoch)
                    instance.view.querySelector('.refreshError').textContent =
                        action === 'Start' ? messages.refreshStartError : messages.refreshCancelError;
                return null;
            }).then(function (status) {
                instance.refreshAction = false;
                if (epoch === instance.viewEpoch) refreshControls(instance, instance.refreshAvailable);
                if (instance.refreshVisible) pollStatus(instance, instance.viewEpoch);
                return status;
            });
    }

    function onSubmit(event) {
        event.preventDefault();
        var instance = this;
        var epoch = instance.viewEpoch;
        if (editingBlocked(instance) || instance.channelScheduleChecks.size || instance.channelSchedulePending ||
            instance.diagnostics && instance.diagnostics.repositorySaving) return false;
        scheduleFeedback(instance, '.scheduleSaveStatus',
            localizedText("inline.56779d04b4bdec992b19", 'Settings were not saved. Check the validation messages above.'), true);
        clearSettingError(instance);
        // The server keeps its persisted reporting destination on full saves; only Save repository changes it.
        var config = Object.assign({}, instance.config);
        var coordinates = instance.view.querySelector('.txtLatLon').value.trim();
        var requestInterval = String(instance.view.querySelector('.apiRequestIntervalSeconds').value || '').trim();
        if (!/^[0-9]+$/.test(requestInterval) || Number(requestInterval) < 1 || Number(requestInterval) > 30) {
            settingError(instance, '.apiRequestIntervalSeconds', localizedText("inline.8a8bdcb3459c89a33771", 'Use a whole number from 1 to 30 for the API request interval.'));
            return false;
        }
        var maximumSimultaneousCatalogRequests = String(instance.view.querySelector('.maximumSimultaneousCatalogRequests').value || '').trim();
        if (!/^[0-9]+$/.test(maximumSimultaneousCatalogRequests) || Number(maximumSimultaneousCatalogRequests) < 1 || Number(maximumSimultaneousCatalogRequests) > 4) {
            settingError(instance, '.maximumSimultaneousCatalogRequests', localizedText("inline.aeb8b4986ab29629f0d4", 'Use a whole number from 1 to 4 for maximum simultaneous catalog requests.'));
            return false;
        }
        var discoveryDeadline = String(instance.view.querySelector('.discoveryDeadlineHours').value || '').trim();
        var maximumRateLimitWait = String(instance.view.querySelector('.maximumRateLimitWaitMinutes').value || '').trim();
        if (!/^[0-9]+$/.test(maximumRateLimitWait) || Number(maximumRateLimitWait) < 5 || Number(maximumRateLimitWait) > 60) {
            settingError(instance, '.maximumRateLimitWaitMinutes', localizedText("inline.765eccc62fddf0d6f609", 'Use a whole number from 5 to 60 for the maximum rate-limit wait per refresh.'));
            return false;
        }
        var rateLimitRetries = String(instance.view.querySelector('.maximumConsecutiveRateLimitRetries').value).trim();
        if (!/^[0-9]+$/.test(rateLimitRetries) || Number(rateLimitRetries) > 10) {
            settingError(instance, '.maximumConsecutiveRateLimitRetries', localizedText("inline.86143f24e90b03ea9306", 'Use a whole number from 0 to 10 for consecutive HTTP 429 retries.'));
            return false;
        }
        var forbiddenRetries = String(instance.view.querySelector('.maximumForbiddenRetries').value).trim();
        if (!/^[0-9]+$/.test(forbiddenRetries) || Number(forbiddenRetries) < 1 || Number(forbiddenRetries) > 20) {
            settingError(instance, '.maximumForbiddenRetries', localizedText("inline.5d5aaebdcbb43c94edbf", 'Use a whole number from 1 to 20 for HTTP 403 retries per refresh.'));
            return false;
        }
        if (!/^[0-9]+$/.test(discoveryDeadline) || Number(discoveryDeadline) < 2 || Number(discoveryDeadline) > 48) {
            settingError(instance, '.discoveryDeadlineHours', localizedText("inline.da6ad864a1d315a597ad", 'Use a whole number from 2 to 48 for the discovery deadline.'));
            return false;
        }
        var importDeadline = String(instance.view.querySelector('.importDeadlineHours').value || '').trim();
        if (!/^[0-9]+$/.test(importDeadline) || Number(importDeadline) < 1 || Number(importDeadline) > 100) {
            settingError(instance, '.importDeadlineHours', localizedText("inline.f00f3bc5bbef3c9a5640", 'Use a whole number from 1 to 100 for the import deadline.'));
            return false;
        }
        var maxStationCount = String(instance.view.querySelector('.maxStationCount').value || '').trim();
        if (maxStationCount !== '' && (!/^[0-9]+$/.test(maxStationCount) || Number(maxStationCount) < 5 || Number(maxStationCount) > 100000)) {
            settingError(instance, '.maxStationCount', localizedText("inline.f5addaf26c93ccf2d5d1", 'Use unlimited (blank) or a whole number from 5 to 100000 for Max Station Count.'));
            return false;
        }
        var traversalDepth = String(instance.view.querySelector('.traversalDepthLimit').value || '').trim();
        if (!/^[0-9]+$/.test(traversalDepth) || Number(traversalDepth) < 3 || Number(traversalDepth) > 50) {
            settingError(instance, '.traversalDepthLimit', localizedText("inline.f22ce928e9e88a2054a1", 'Use a whole number from 3 to 50 for the traversal depth limit.'));
            return false;
        }
        var observationEnabled = instance.view.querySelector('.verifyStoredLibraryAfterImport').checked;
        var observationWait = String(instance.view.querySelector('.storedLibraryObservationSeconds').value || '').trim();
        var validObservationWait = /^[0-9]+$/.test(observationWait) && Number(observationWait) >= 5 && Number(observationWait) <= 600;
        if (observationEnabled && !validObservationWait) {
            settingError(instance, '.storedLibraryObservationSeconds', localizedText("inline.ce092bfaf1e1ff67372c", 'Use a whole number from 5 to 600 for the stored-library observation wait.'));
            return false;
        }
        for (var i = 0; i < progressiveSettings.length; i++) {
            var setting = progressiveSettings[i];
            var value = String(instance.view.querySelector(setting[1]).value || '').trim();
            if (!/^[0-9]+$/.test(value) || Number(value) < 1 || Number(value) > setting[2]) {
                settingError(instance, setting[1], formatMessage('progressiveValidation', { maximum: formattedNumber(setting[2]), setting: setting[4] }));
                return false;
            }
            config[setting[0]] = Number(value);
        }
        var localEnabled = instance.view.querySelector('[data-category="EnableLocalRadio"]').checked;
        var browsing = browsingSelected(instance);
        var setupProblems = setupErrors(instance);
        renderReadiness(instance);
        if (browsing && Object.keys(setupProblems).length) {
            message(instance, Object.keys(setupProblems).map(function (key) { return setupProblems[key]; }).join(' '));
            if (setupProblems.presets) focusSetting(instance, instance.view.querySelector('.txtUsername'));
            else if (setupProblems.local && instance.view.querySelector('.localSource').value === 'coordinates')
                focusSetting(instance, instance.view.querySelector('.txtLatLon'));
            return false;
        }
        var source = instance.view.querySelector('.localSource').value;
        var useCoordinates = localEnabled && source === 'coordinates';
        var hasSavedRegion = (config.LocalCities || []).some(function (item) {
            return item && item.Enabled !== false && /^r[1-9][0-9]{0,9}$/.test(item.Id);
        });
        if (browsing && localEnabled && source !== 'coordinates' && (source !== 'regions' ||
            !hasSavedRegion)) {
            message(instance, localizedText("inline.36f58c6033530456e3e4", 'Choose valid coordinates or at least one enabled saved city or region for Local Radio.'));
            return false;
        }
        var parts = coordinates.split(',');
        if (browsing && useCoordinates && (parts.length !== 2 || parts.some(function (part) {
            return !/^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(part.trim()) || !isFinite(Number(part));
        }) || Math.abs(Number(parts[0])) > 90 || Math.abs(Number(parts[1])) > 180)) {
            message(instance, localizedText("inline.366754060a8035755ee0", 'Enter finite latitude (-90..90), longitude (-180..180), separated by a comma.'));
            return false;
        }
        config.SchemaVersion = 1;
        config.ConfigurationCompleted = browsing;
        config.Username = instance.view.querySelector('.txtUsername').value.trim() || null;
        config.LatLon = coordinates || null;
        config.ApiRequestIntervalSeconds = Number(requestInterval);
        config.MaximumSimultaneousCatalogRequests = Number(maximumSimultaneousCatalogRequests);
        config.MaximumRateLimitWaitMinutes = Number(maximumRateLimitWait);
        config.MaximumConsecutiveRateLimitRetries = Number(rateLimitRetries);
        config.EnableForbiddenRetries = instance.view.querySelector('.enableForbiddenRetries').checked;
        config.MaximumForbiddenRetries = Number(forbiddenRetries);
        config.ImportDeadlineHours = Number(importDeadline);
        config.DiscoveryDeadlineHours = Number(discoveryDeadline);
        config.MaxStationCount = maxStationCount === '' ? null : Number(maxStationCount);
        config.MaxStationCountUnlimited = maxStationCount === '';
        config.TraversalDepthLimit = Number(traversalDepth);
        config.PodcastEpisodeOrder = instance.view.querySelector('.podcastEpisodeOrder').value;
        config.LibraryLanguage = instance.view.querySelector('.libraryLanguage').value;
        config.EnableCatalogIdentityDiagnostics = instance.view.querySelector('.enableCatalogIdentityDiagnostics').checked;
        config.CaptureCatalogErrorResponse = instance.view.querySelector('.captureCatalogErrorResponse').checked;
        config.VerifyStoredLibraryAfterImport = observationEnabled;
        if (validObservationWait) config.StoredLibraryObservationSeconds = Number(observationWait);
        config.AllowDirectHlsPlayback = instance.view.querySelector('.allowDirectHlsPlayback').checked;
        config.HideRegionalGenres = instance.view.querySelector('.hideRegionalGenres').checked;
        config.IncludeMusicSubgenres = instance.view.querySelector('.includeMusicSubgenres').checked;
        config.AllowPartialCatalogImport = instance.view.querySelector('.allowPartialCatalogImport').checked;
        config.EnableOverlappedCategoryDiscovery = instance.view.querySelector('.enableOverlappedCategoryDiscovery').checked;
        config.EnableDiscoveryProgressiveImport = instance.view.querySelector('.enableDiscoveryProgressiveImport').checked;
        config.DiscoveryImportRiskToken = null;
        config.RefreshSchedules = Array.from(instance.refreshSchedules)
            .filter(function (entry) { return entry[1] > 0; })
            .map(function (entry) { return { Category: entry[0], IntervalHours: entry[1] }; });
        config.UseCoordinates = useCoordinates;
        var savedSource = normalizeLocalSource(config.LocalRadioSource);
        config.LocalRadioSource = source === (savedSource === 'cities' ? 'regions' : savedSource)
            ? config.LocalRadioSource : source || null;
        if (localEnabled && source === 'regions') config.LocalMode = 'selected';
        categories.forEach(function (spec) {
            config[spec[0]] = instance.view.querySelector('[data-category="' + spec[0] + '"]').checked;
        });
        var filteringChanged = JSON.stringify(filteringSnapshot(config)) !==
            JSON.stringify(filteringSnapshot(instance.savedFilteringConfig || {}));
        var libraryLanguageChanged = (config.LibraryLanguage || 'en') !==
            ((instance.config && instance.config.LibraryLanguage) || 'en');
        instance.saving = true;
        instance.lockError = '';
        scheduleFeedback(instance, '.scheduleSaveStatus', localizedText("inline.70805d7892b373e72519", 'Saving all settings...'));
        refreshControls(instance, instance.refreshAvailable);
        loading.show();
        var requiresRiskToken = config.EnableDiscoveryProgressiveImport &&
            !(instance.config.EnableDiscoveryProgressiveImport === true &&
                instance.config.DiscoveryImportRiskVersion === 2 && instance.config.DiscoveryImportRiskAcceptedUtc);
        var diagnosticStarted = Date.now();
        diagnosticsDashboardEvent(instance, 'settings_save', 'started', diagnosticStarted);
        var save = requiresRiskToken
            ? ApiClient.ajax({
                type: 'POST', dataType: 'json',
                url: ApiClient.getUrl('TuneIn/DiscoveryImport/Acknowledge', { Version: 2, Accepted: true })
            }).then(function (result) {
                if (!result || !result.Token) throw new Error('Risk acknowledgement was not recorded.');
                config.DiscoveryImportRiskToken = result.Token;
                return ApiClient.updatePluginConfiguration(pluginId, config);
            })
            : ApiClient.updatePluginConfiguration(pluginId, config);
        save.then(function (result) {
            diagnosticsDashboardEvent(instance, 'settings_save', 'completed', diagnosticStarted);
            if (epoch === instance.viewEpoch) {
                instance.setupSaved = true;
                instance.setupDirty = false;
                config.DiscoveryImportRiskToken = null;
                if (requiresRiskToken) {
                    config.DiscoveryImportRiskVersion = 2;
                    config.DiscoveryImportRiskAcceptedUtc = new Date().toISOString();
                }
                instance.view.querySelector('.discoveryRiskUpgradeNotice').hidden = true;
                instance.config = config;
                diagnosticsLoad(instance);
                if (!config.CaptureCatalogErrorResponse) clearResponsePreview(instance);
                showSaveHistory(instance, true, !configurationRequired(config));
                instance.savedFilteringConfig = JSON.parse(JSON.stringify(config));
                renderScheduleChanges(instance);
                scheduleFeedback(instance, '.scheduleSaveStatus',
                    localizedText("inline.06469a364b52ab8828f2", 'Settings saved and locked. Saving did not start a refresh.'));
                if (filteringChanged) {
                    instance.refreshDefaultPending = false;
                    instance.refreshSection.open = true;
                }
                if (libraryLanguageChanged) {
                    var languageNotice = instance.view.querySelector('.libraryLanguageRefreshNotice');
                    languageNotice.textContent = localizedText('library.refreshAfterLanguageChange',
                        'Shared library language saved. Use Catalog Refresh to refresh all enabled categories or refresh each category individually. Saving did not start a refresh.');
                    languageNotice.hidden = false;
                }
                if (filteringChanged && instance.selectionDeletionPending) {
                    var deletionNotice = instance.view.querySelector('.stationDeletionNotice');
                    deletionNotice.textContent = localizedText("inline.851f0d06cd253297c399", 'Saved station selections are scheduled for deletion. Start Catalog Refresh to update the Emby library with these changes.');
                    deletionNotice.hidden = false;
                }
                instance.selectionDeletionPending = false;
                renderReadiness(instance);
            }
            instance.settingsLocked = true;
            if (epoch !== instance.viewEpoch) return;
            Dashboard.processPluginConfigurationUpdateResult(result);
            message(instance, browsingStatus(config), configurationRequired(config), false);
            renderCatalogRefreshPrompt(instance);
        }, function (error) {
            diagnosticsDashboardEvent(instance, 'settings_save', 'failed', diagnosticStarted);
            if (epoch !== instance.viewEpoch) return;
            console.error('Unable to save TuneIn configuration.', error);
            message(instance, localizedText("inline.90c6fbd85b17118d0554", 'Configuration was not saved. Check the settings lock, validation, connectivity and administrator access, then retry.'));
            scheduleFeedback(instance, '.scheduleSaveStatus',
                localizedText("inline.5306d43b3d05c3c9798b", 'Settings were not saved. Check the settings lock, validation, connectivity and administrator access, then retry.'), true);
        }).finally(function () {
            instance.saving = false;
            if (!instance.refreshVisible) return;
            instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
            refreshControls(instance, false);
            pollStatus(instance, instance.viewEpoch);
            if (epoch === instance.viewEpoch) loading.hide();
        });
        return false;
    }

    function View(view, params) {
        BaseView.apply(this, arguments);
        var instance = this;
        instance.refreshSection = view.querySelector('.tuneInRefresh');
        instance.maintenanceSection = view.querySelector('.maintenanceSummary').parentNode;
        instance.refreshCategoryRows = new Map();
        instance.refreshSchedules = new Map();
        instance.channelScheduleChecks = new Map();
        instance.channelScheduleErrors = new Set();
        instance.selectorErrors = new Map();
        instance.setupControlsReady = false;
        var helpStates = new WeakMap();
        view.querySelectorAll('.tuneInHelp, .tuneInArtworkHelp').forEach(function (help) {
            var state = { pinned: false, hovering: false, dismissed: false };
            helpStates.set(help, state);
            function positionHelp() {
                var popup = help.querySelector(':scope > :not(summary)');
                var anchor = help.getBoundingClientRect();
                var bounds = popup.getBoundingClientRect();
                var width = document.documentElement.clientWidth;
                var height = document.documentElement.clientHeight;
                var scale = anchor.width / help.offsetWidth || 1;
                var alignLockHelp = popup.id === 'tuneInLockHelpText';
                var right = !alignLockHelp && anchor.right + bounds.width <= width - 8;
                var left = right ? anchor.width : alignLockHelp
                    ? Math.max(8 - anchor.left, anchor.width - bounds.width)
                    : Math.max(8 - anchor.left, Math.min(0, width - 8 - bounds.width - anchor.left));
                var top = right ? Math.max(8 - anchor.top, Math.min(0, height - 8 - bounds.height - anchor.top))
                    : anchor.height;
                if (!right && anchor.bottom + bounds.height > height - 8 && anchor.top >= bounds.height + 8)
                    top = -bounds.height;
                help.style.setProperty('--tunein-help-left', left / scale + 'px');
                help.style.setProperty('--tunein-help-top', top / scale + 'px');
            }
            help.addEventListener('pointerenter', function (event) {
                if (event.pointerType !== 'mouse' && event.pointerType !== 'pen') return;
                state.hovering = true;
                state.dismissed = false;
                help.open = true;
                positionHelp();
            });
            help.addEventListener('pointerleave', function (event) {
                if (event.pointerType !== 'mouse' && event.pointerType !== 'pen') return;
                state.hovering = false;
                state.dismissed = false;
                help.open = state.pinned;
            });
            help.querySelector('summary').addEventListener('click', function (event) {
                event.preventDefault();
                state.pinned = !state.pinned;
                state.dismissed = !state.pinned;
                help.open = state.pinned || (state.hovering && !state.dismissed);
                if (help.open) positionHelp();
            });
        });
        view.addEventListener('keydown', function (event) {
            if (event.key !== 'Escape' || !event.target.closest) return;
            var help = event.target.closest('.tuneInHelp, .tuneInArtworkHelp');
            if (!help || !help.open) return;
            var state = helpStates.get(help);
            if (state) {
                state.pinned = false;
                state.dismissed = true;
            }
            help.open = false;
            help.querySelector('summary').focus();
            event.preventDefault();
            event.stopPropagation();
        });
        ['.globalSummary', '.categoriesSummary', '.stationSelectionsSummary', '.maintenanceSummary'].forEach(function (selector) {
            bindDisclosure(view.querySelector(selector));
        });
        bindDisclosure(view.querySelector('.browsingSummary'), function () {
            if (!view.querySelector('.browsingSummary').parentNode.open) expandFilteringGroups(instance);
        });
        bindDisclosure(view.querySelector('.refreshSummary'), function () { instance.refreshDefaultPending = false; });
        view.querySelector('.settingsLocked').addEventListener('change', function () { return changeSettingsLock(instance); });
        view.querySelector('.tuneInLibraryName').addEventListener('input', function (event) { event.stopPropagation(); });
        view.querySelector('.tuneInLibraryName').addEventListener('change', function (event) { event.stopPropagation(); });
        view.querySelector('.tuneInLibraryNameSave').addEventListener('click', function () { return saveLibraryName(instance, false); });
        view.querySelector('.tuneInLibraryNameReset').addEventListener('click', function () { return saveLibraryName(instance, true); });
        view.querySelector('.tuneInLibraryNameReload').addEventListener('click', function () { return loadLibraryName(instance); });
        view.querySelector('.tuneInHeroMotion').addEventListener('change', function () {
            instance.heroMotionPaused = !this.checked;
            try {
                window.localStorage.setItem('tunein.hero.motion.paused', String(instance.heroMotionPaused));
                instance.heroMotionStorageError = false;
            } catch (error) {
                instance.heroMotionStorageError = true;
            }
            renderHeroMotion(instance);
        });
        view.querySelector('.configurationCompleted').addEventListener('change', function () { editing(instance); setupChanged(instance); });
        view.querySelector('.verifyStoredLibraryAfterImport').addEventListener('change', function () { editing(instance); });
        view.querySelector('.tuneInAdvancedGuideLink').addEventListener('click', function (event) {
            event.preventDefault();
            event.stopPropagation();
            var guide = view.querySelector('.tuneInAdvancedGuide');
            guide.showModal();
            guide.scrollTop = 0;
        });
        view.querySelector('.tuneInAdvancedGuideClose').addEventListener('click', function () {
            view.querySelector('.tuneInAdvancedGuide').close();
        });
        view.querySelector('.tuneInAdvancedGuide').addEventListener('close', function () {
            view.querySelector('.tuneInAdvancedGuideLink').focus();
        });
        ['Artwork', 'Filtering', 'Refresh', 'Deletion'].forEach(function (name) {
            var link = view.querySelector('.tuneIn' + name + 'GuideLink');
            var dialog = view.querySelector('#tuneIn' + name + 'Guide');
            link.addEventListener('click', function (event) {
                event.preventDefault();
                event.stopPropagation();
                dialog.showModal();
            });
            view.querySelector('.tuneIn' + name + 'GuideClose').addEventListener('click', function () {
                dialog.close();
            });
            dialog.addEventListener('close', function () {
                if (instance.refreshVisible) link.focus();
            });
        });
        view.querySelector('.enableDiscoveryProgressiveImport').addEventListener('change', function () {
            if (this.checked) {
                this.checked = false;
                instance.discoveryRiskAccepted = false;
                view.querySelector('.discoveryRiskAccepted').checked = false;
                view.querySelector('.discoveryRiskConfirm').disabled = true;
                var needsPartialImport = !view.querySelector('.allowPartialCatalogImport').checked;
                view.querySelector('.discoveryRiskPartialRequirement').hidden = !needsPartialImport;
                view.querySelector('.discoveryRiskConfirm').textContent =
                    needsPartialImport ? localizedText("inline.6e6b90ebdf0adf869e8b", 'Accept and enable both') : localizedText("inline.ea9ac3e0bdc363860861", 'Accept and continue');
                view.querySelector('.discoveryRiskDialog').setAttribute('aria-describedby', needsPartialImport
                    ? 'discoveryRiskDescription discoveryRiskPartialRequirement' : 'discoveryRiskDescription');
                view.querySelector('.discoveryRiskDialog').showModal();
            } else {
                instance.discoveryRiskAccepted = false;
            }
            showProgressivePacing(instance);
            editing(instance);
        });
        view.querySelector('.discoveryRiskAccepted').addEventListener('change', function () {
            view.querySelector('.discoveryRiskConfirm').disabled = !this.checked;
        });
        view.querySelector('.discoveryRiskCancel').addEventListener('click', function () {
            view.querySelector('.discoveryRiskDialog').close();
        });
        view.querySelector('.discoveryRiskConfirm').addEventListener('click', function () {
            if (!view.querySelector('.discoveryRiskAccepted').checked || editingBlocked(instance)) return;
            instance.discoveryRiskAccepted = true;
            if (!view.querySelector('.discoveryRiskPartialRequirement').hidden)
                view.querySelector('.allowPartialCatalogImport').checked = true;
            view.querySelector('.enableDiscoveryProgressiveImport').checked = true;
            view.querySelector('.discoveryRiskDialog').close();
            showProgressivePacing(instance);
            editing(instance);
            setupChanged(instance);
        });
        view.querySelector('.discoveryRiskDialog').addEventListener('close', function () {
            view.querySelector('.enableDiscoveryProgressiveImport').focus();
        });
        view.querySelector('.optionalChecksRun').addEventListener('click', function () { return runOptionalChecks(instance); });
        view.querySelector('.skipOptionalChecks').addEventListener('input', function (event) { event.stopPropagation(); });
        view.querySelector('.skipOptionalChecks').addEventListener('change', function (event) {
            event.stopPropagation();
            return saveOptionalChecks(instance, this.checked);
        });
        var dialog = view.querySelector('.tuneInRefreshRecoveryDialog');
        instance.refreshSection.addEventListener('toggle', function () {
            if (!instance.refreshSection.open && dialog.open) dialog.close();
            if (!instance.refreshSection.open || !instance.refreshVisible) return;
            instance.refreshGeneration = (instance.refreshGeneration || 0) + 1;
            feedbackMessage(view.querySelector('.refreshStatus'), localizedText("inline.8b677d754bdff65c9c49", 'Reading refresh status...'));
            view.querySelector('.refreshCategoryNote').textContent = '';
            refreshControls(instance, false);
            pollStatus(instance, instance.viewEpoch);
        });
        view.querySelector('form').addEventListener('submit', onSubmit.bind(this));
        view.querySelector('form').addEventListener('invalid', function (event) {
            scheduleFeedback(instance, '.scheduleSaveStatus',
                localizedText("inline.56779d04b4bdec992b19", 'Settings were not saved. Check the validation messages above.'), true);
            for (var parent = event.target.parentElement; parent && parent !== view; parent = parent.parentElement) {
                if (parent.tagName === 'DETAILS') parent.open = true;
            }
        }, true);
        function settingsChanged(event) {
            if (event && event.target === view.querySelector('.settingsLocked')) return;
            if (event && event.target === instance.invalidSettingField && event.target.validity && event.target.validity.valid) {
                clearSettingError(instance);
                message(instance, '', false, false);
            }
            setupChanged(instance);
        }
        view.querySelector('form').addEventListener('input', settingsChanged);
        view.querySelector('form').addEventListener('change', settingsChanged);
        view.querySelector('.artworkUpload').addEventListener('click', function () {
            if (!instance.artworkBusy && !instance.artworkPreflight && !editingBlocked(instance)) view.querySelector('.artworkFile').click();
        });
        view.querySelector('.artworkFile').addEventListener('input', function (event) { event.stopPropagation(); });
        view.querySelector('.artworkFile').addEventListener('change', function (event) {
            event.stopPropagation();
            var file = this.files && this.files[0];
            this.value = '';
            if (!file || instance.artworkBusy || instance.artworkPreflight) return;
            if (editingBlocked(instance)) {
                feedbackMessage(view.querySelector('.artworkUploadMessage'), localizedText("inline.5eafb5eb78e416f34368", 'Unlock settings and wait for active work before verifying artwork.'), true);
                return;
            }
            instance.artworkSelectedFile = file;
            view.querySelector('.artworkVerifyText').textContent = formatMessage('artworkFileSelected', { name: file.name });
            view.querySelector('.artworkVerifyDialog').showModal();
        });
        view.querySelector('.artworkVerifyStart').addEventListener('click', function () {
            var file = instance.artworkSelectedFile;
            if (!file || instance.artworkPreflight) return;
            view.querySelector('.artworkVerifyDialog').close();
            if (editingBlocked(instance)) {
                instance.artworkSelectedFile = null;
                feedbackMessage(view.querySelector('.artworkUploadMessage'), localizedText("inline.5eafb5eb78e416f34368", 'Unlock settings and wait for active work before verifying artwork.'), true);
                return;
            }
            var epoch = instance.viewEpoch;
            var preflight = instance.artworkPreflightGeneration = (instance.artworkPreflightGeneration || 0) + 1;
            instance.artworkPreflight = true;
            view.querySelector('.artworkUpload').disabled = true;
            return checkArtworkStorage(instance).then(function (result) {
                if (epoch !== instance.viewEpoch || preflight !== instance.artworkPreflightGeneration) return;
                instance.artworkPreflight = false;
                view.querySelector('.artworkUpload').disabled = !!editingBlocked(instance);
                if (result.Writable === true) {
                    instance.artworkSelectedFile = null;
                    return uploadArtwork(instance, file);
                }
                view.querySelector('.artworkStorageError').textContent = result.Message;
                view.querySelector('.artworkStorageDialog').showModal();
            });
        });
        view.querySelector('.artworkStorageContinue').addEventListener('click', function () {
            var file = instance.artworkSelectedFile;
            instance.artworkSelectedFile = null;
            view.querySelector('.artworkStorageDialog').close();
            return uploadArtwork(instance, file);
        });
        function cancelArtworkStorage() {
            instance.artworkSelectedFile = null;
            var dialog = view.querySelector('.artworkStorageDialog');
            if (dialog.open) dialog.close();
        }
        view.querySelector('.artworkStorageCancel').addEventListener('click', cancelArtworkStorage);
        view.querySelector('.artworkStorageDialog').addEventListener('cancel', cancelArtworkStorage);
        function cancelArtworkVerification() {
            instance.artworkSelectedFile = null;
            var verifyDialog = view.querySelector('.artworkVerifyDialog');
            if (verifyDialog.open) verifyDialog.close();
        }
        view.querySelector('.artworkVerifyCancel').addEventListener('click', cancelArtworkVerification);
        view.querySelector('.artworkVerifyDialog').addEventListener('cancel', cancelArtworkVerification);
        view.querySelector('.artworkApproveUnscanned').addEventListener('input', function (event) { event.stopPropagation(); });
        view.querySelector('.artworkApproveUnscanned').addEventListener('change', function (event) {
            event.stopPropagation();
            view.querySelector('.artworkInstall').disabled = !this.checked;
        });
        view.querySelector('.artworkInstall').addEventListener('click', function () { return installArtwork(instance); });
        view.querySelector('.artworkDiscard').addEventListener('click', function () { return discardArtwork(instance); });
        view.querySelector('.artworkConfirmDialog').addEventListener('cancel', function () { return discardArtwork(instance); });
        view.querySelector('.artworkRefreshNow').addEventListener('click', function () { return refreshArtwork(instance); });
        view.querySelector('.artworkRefreshLater').addEventListener('click', function () {
            view.querySelector('.artworkRefreshDialog').close();
            feedbackMessage(view.querySelector('.artworkUploadMessage'), localizedText("inline.9eb789c3c607c8209372", 'Pack installed. No artwork was reapplied.'));
        });
        view.querySelector('.refreshStart').addEventListener('click', function () { return doRefresh(instance, 'Start'); });
        view.querySelector('.refreshCancel').addEventListener('click', function () { return doRefresh(instance, 'Cancel'); });
        view.querySelector('.refreshLogButton').addEventListener('click', function () { return retrieveRefreshLog(instance); });
        view.querySelector('.refreshResponseButton').addEventListener('click', function () { return retrieveResponsePreview(instance); });
        view.querySelector('.refreshResponseCompareButton').addEventListener('click', function () { return compareResponse(instance); });
        view.querySelector('.diagnosticsCapture').addEventListener('click', function () { return diagnosticsCapture(instance); });
        view.querySelector('#diagnosticsScope').addEventListener('change', function () { diagnosticsControls(instance); });
        view.querySelector('.diagnosticsStart').addEventListener('click', function () { return diagnosticsRecordingAction(instance, 'start'); });
        view.querySelector('.diagnosticsStop').addEventListener('click', function () { return diagnosticsRecordingAction(instance, 'stop'); });
        view.querySelector('.diagnosticsDeleteRecording').addEventListener('click', function () { return diagnosticsRecordingAction(instance, 'delete'); });
        view.querySelector('.diagnosticsDeleteAllRecordings').addEventListener('click', function () { diagnosticsDeleteAllRecordings(instance); });
        view.querySelector('.diagnosticsPacks').addEventListener('change', function () { return diagnosticsSelect(instance); });
        view.querySelector('.diagnosticsDestination').addEventListener('change', function () { diagnosticsDestinationChanged(instance); });
        view.querySelector('.diagnosticsCustomRepository').addEventListener('input', function () { diagnosticsDestinationChanged(instance); });
        view.querySelector('.diagnosticsRepositorySave').addEventListener('click', function () { return diagnosticsSaveRepository(instance); });
        view.querySelector('.diagnosticsReviewed').addEventListener('change', function () {
            diagnosticsClearDraftLink(instance);
            instance.diagnostics.reviewVersion++;
            diagnosticsControls(instance);
        });
        view.querySelector('.diagnosticsDownload').addEventListener('click', function () {
            var pack = instance.diagnostics.preview;
            if (!pack || this.disabled) return;
            var url;
            try {
                url = URL.createObjectURL(new Blob([pack.PreviewText], { type: 'application/json' }));
                var link = document.createElement('a');
                link.href = url;
                link.download = pack.FileName;
                link.click();
                diagnosticsMessage(instance, localizedText("inline.eb34035ea1257660bc77", 'Downloaded the exact redacted preview. Nothing was uploaded.'));
            } catch (error) {
                diagnosticsMessage(instance, localizedText("inline.8267776afe799834e0cc", 'Could not download the diagnostic pack. Try again.'), true);
            } finally {
                if (url) URL.revokeObjectURL(url);
            }
        });
        view.querySelector('.diagnosticsOpen').addEventListener('click', function (event) {
            if (event) { event.preventDefault(); event.stopPropagation(); }
            return diagnosticsDraft(instance);
        });
        view.querySelector('.diagnosticsDelete').addEventListener('click', function () { diagnosticsDelete(instance, false); });
        view.querySelector('.diagnosticsDeleteAll').addEventListener('click', function () { diagnosticsDelete(instance, true); });
        view.querySelector('.diagnosticsDeleteCancel').addEventListener('click', function () {
            instance.diagnostics.deleteTarget = null;
            view.querySelector('.diagnosticsDeleteDialog').close();
        });
        view.querySelector('.diagnosticsDeleteConfirm').addEventListener('click', function () { return diagnosticsConfirmDelete(instance); });
        view.querySelector('.diagnosticsDeleteDialog').addEventListener('close', function () {
            var state = instance.diagnostics;
            state.deleteTarget = null;
            if (state.deleteFocus && !state.deleteFocus.disabled) state.deleteFocus.focus();
            else view.querySelector('.diagnosticsCapture').focus();
        });
        view.querySelector('.cleanupPreview').addEventListener('click', function () { return doCleanup(instance, false); });
        view.querySelector('.cleanupConfirm').addEventListener('click', function () { return doCleanup(instance, true); });
        view.querySelector('.cleanupCancel').addEventListener('click', function () { return stopCleanup(instance); });
        view.querySelector('.cleanupScope').addEventListener('change', function () {
            clearCleanupPreview(instance);
            clearStationMatches(instance);
            refreshControls(instance, instance.refreshAvailable);
        });
        view.querySelector('.cleanupStationReference').addEventListener('input', function () {
            clearCleanupPreview(instance);
            clearStationMatches(instance);
            refreshControls(instance, instance.refreshAvailable);
        });
        view.querySelector('.cleanupStationReference').addEventListener('keydown', function (event) {
            if (event.key !== 'Enter') return;
            event.preventDefault();
            if (stationReferenceLike(view.querySelector('.cleanupStationReference').value.trim())) return doCleanup(instance, false);
            return searchCleanupStations(instance);
        });
        view.querySelector('.cleanupStationSearch').addEventListener('click', function () { return searchCleanupStations(instance); });
        view.querySelector('.cleanupBackupVerified').addEventListener('change', function () {
            refreshControls(instance, instance.refreshAvailable);
        });
        view.querySelector('.backupStart').addEventListener('click', function () { return readBackup(instance, true); });
        view.querySelector('.cleanupBack').addEventListener('click', function () {
            clearCleanupPreview(instance);
            refreshControls(instance, instance.refreshAvailable);
            view.querySelector('.maintenanceSummary').focus();
        });
        instance.maintenanceSection.addEventListener('toggle', function () {
            if (!instance.maintenanceSection.open) { clearCleanupPreview(instance); clearStationMatches(instance); }
            else return readBackup(instance, false);
        });
        dialog.addEventListener('close', function () {
            if (!dialog.open) instance.refreshRecovery = null;
        });
        [['.refreshResumeFirst', true], ['.refreshNewFirst', false]].forEach(function (choice) {
            view.querySelector(choice[0]).addEventListener('click', function () {
                var recovery = instance.refreshRecovery;
                instance.refreshRecovery = null;
                dialog.close();
                if (recovery) return doRefresh(instance, 'Start', recovery.category,
                    { id: recovery.id, resume: choice[1] });
            });
        });
        view.querySelector('.channelScheduleConfirm').addEventListener('click', function () {
            closeChannelScheduleDialog(instance);
        });
        view.querySelector('.channelScheduleAdjust').addEventListener('click', function () {
            adjustChannelSchedule(instance);
        });
        view.querySelector('.channelScheduleDialog').addEventListener('close', function () {
            if (instance.channelSchedulePending) adjustChannelSchedule(instance);
        });
    }

    function stopPinnedHeader(instance) {
        if (instance.headerObserver) instance.headerObserver.disconnect();
        if (instance.headerResize) window.removeEventListener('resize', instance.headerResize);
        instance.headerObserver = null;
        instance.headerResize = null;
        var header = instance.view.querySelector('.tuneInPinned');
        if (header) {
            header.setAttribute('data-pinned', 'false');
            instance.view.style.setProperty('--tunein-header-height', '0px');
        }
    }

    function watchPinnedHeader(instance) {
        stopPinnedHeader(instance);
        var header = instance.view.querySelector('.tuneInPinned');
        if (!header || typeof ResizeObserver !== 'function') return;
        var update = function () {
            if (instance.headerResize !== update) return;
            var height = header.getBoundingClientRect().height;
            var pinned = height > 0 && height <= document.documentElement.clientHeight * .45;
            header.setAttribute('data-pinned', String(pinned));
            instance.view.style.setProperty('--tunein-header-height', pinned ? height + 'px' : '0px');
        };
        instance.headerResize = update;
        instance.headerObserver = new ResizeObserver(update);
        instance.headerObserver.observe(header);
        window.addEventListener('resize', update);
        update();
    }

    function showLibraryArtwork(view) {
        var hero = view.querySelector('.tuneInHero');
        var art = hero && hero.querySelector('.tuneInHeroArt');
        if (!art || art.getAttribute('src') || typeof ApiClient.accessToken !== 'function') return;
        art.onload = function () { hero.hidden = false; };
        art.onerror = function () { hero.hidden = true; };
        // An img request cannot send Emby's auth header, so pass the session token like Emby's own image URLs.
        art.src = ApiClient.getUrl('TuneIn/PanelArtwork', { v: '2', api_key: ApiClient.accessToken() });
    }

    function libraryNameCurrent(instance, state) {
        return instance.refreshVisible && instance.libraryNameState === state && instance.viewEpoch === state.epoch;
    }

    function loadLibraryName(instance) {
        var state = instance.libraryNameState;
        if (!state || state.busy) return;
        state.busy = true;
        state.current = null;
        feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'), localizedText("inline.7feaaf453fa5548723a9", 'Reading library name...'));
        editing(instance);
        return ApiClient.ajax({ type: 'GET', dataType: 'json', url: ApiClient.getUrl('TuneIn/Library/Name') })
            .then(function (result) {
                if (!libraryNameCurrent(instance, state)) return;
                if (!result || typeof result.Name !== 'string') throw new Error(localizedText("inline.b91bf5f03625eed07143", 'Invalid library name response'));
                state.current = result.Name;
                instance.view.querySelector('.tuneInLibraryName').value = result.Name;
                feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'), '');
            }).catch(function (error) {
                if (!libraryNameCurrent(instance, state)) return;
                feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'),
                    localizedText("inline.a7b4a66e7508ecabf1ed", 'Could not load the TuneIn library name: {error}', { error: artworkError(error) }), true);
            }).finally(function () {
                if (!libraryNameCurrent(instance, state)) return;
                state.busy = false;
                editing(instance);
            });
    }

    function saveLibraryName(instance, reset) {
        var state = instance.libraryNameState;
        if (!state || state.busy || state.current === null || editingBlocked(instance)) return;
        var name = instance.view.querySelector('.tuneInLibraryName').value.trim();
        if (!reset && (!name || name.length > 100 || /[\u0000-\u001f\u007f-\u009f]/.test(name))) {
            feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'),
                localizedText("inline.8561889a0c8999d90c85", 'Use a name of 1 to 100 characters without control characters.'), true);
            return;
        }
        state.busy = true;
        editing(instance);
        feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'), localizedText("inline.96fc86a2357fb7195ec8", 'Saving library name...'));
        return ApiClient.ajax({ type: 'POST', dataType: 'json', contentType: 'application/json',
            url: ApiClient.getUrl('TuneIn/Library/Name'),
            data: JSON.stringify({ ExpectedName: state.current, Name: name, Reset: reset }) })
            .then(function (result) {
                if (!libraryNameCurrent(instance, state)) return;
                if (!result || typeof result.Name !== 'string') throw new Error(localizedText("inline.b91bf5f03625eed07143", 'Invalid library name response'));
                state.current = result.Name;
                instance.view.querySelector('.tuneInLibraryName').value = result.Name;
                feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'), localizedText("inline.81db846a237308b3176e", 'Library name saved.'));
            }).catch(function (error) {
                if (!libraryNameCurrent(instance, state)) return;
                state.current = null;
                feedbackMessage(instance.view.querySelector('.tuneInLibraryNameStatus'),
                    localizedText("inline.22d65100b3b6ecbd0822", 'Could not confirm the change: {error} Reload the library name before trying again.', { error: artworkError(error) }), true);
            }).finally(function () {
                if (!libraryNameCurrent(instance, state)) return;
                state.busy = false;
                editing(instance);
            });
    }

    function renderHeroMotion(instance) {
        var reduced = instance.heroMotionMedia && instance.heroMotionMedia.matches;
        var toggle = instance.view.querySelector('.tuneInHeroMotion');
        var status = instance.view.querySelector('.tuneInHeroMotionStatus');
        instance.view.querySelector('.tuneInHero').setAttribute('data-motion-paused',
            String(!!reduced || !!instance.heroMotionPaused));
        toggle.checked = !reduced && !instance.heroMotionPaused;
        toggle.disabled = !!reduced;
        status.textContent = reduced ? localizedText("inline.59f2e927cad2eb4abab8", 'Animation paused by your device\'s reduced-motion setting.')
            : instance.heroMotionStorageError ? localizedText("inline.57a3ca62181b860acf97", 'Browser storage unavailable; this choice will not be saved.') : '';
    }

    function stopHeroMotion(instance) {
        if (!instance.heroMotionMedia || !instance.heroMotionChange) return;
        if (instance.heroMotionMedia.removeEventListener)
            instance.heroMotionMedia.removeEventListener('change', instance.heroMotionChange);
        else if (instance.heroMotionMedia.removeListener)
            instance.heroMotionMedia.removeListener(instance.heroMotionChange);
        instance.heroMotionChange = null;
    }

    function startHeroMotion(instance) {
        stopHeroMotion(instance);
        try {
            var stored = window.localStorage.getItem('tunein.hero.motion.paused');
            if (stored === 'true' || stored === 'false') instance.heroMotionPaused = stored === 'true';
            instance.heroMotionStorageError = false;
        } catch (error) {
            instance.heroMotionStorageError = true;
        }
        instance.heroMotionMedia = typeof window.matchMedia === 'function'
            ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
        instance.heroMotionChange = function () { renderHeroMotion(instance); };
        if (instance.heroMotionMedia && instance.heroMotionMedia.addEventListener)
            instance.heroMotionMedia.addEventListener('change', instance.heroMotionChange);
        else if (instance.heroMotionMedia && instance.heroMotionMedia.addListener)
            instance.heroMotionMedia.addListener(instance.heroMotionChange);
        renderHeroMotion(instance);
    }

    Object.assign(View.prototype, BaseView.prototype);

    function resumeView() {
        BaseView.prototype.onResume.apply(this, arguments);
        var instance = this;
        var epoch = instance.viewEpoch = (instance.viewEpoch || 0) + 1;
        instance.config = null;
        instance.settingsLocked = undefined;
        instance.refreshVisible = true;
        startHeroMotion(instance);
        instance.libraryNameState = { epoch: epoch, current: null, busy: false };
        loadLibraryName(instance);
        renderArtworkStorage(instance, null);
        checkArtworkStorage(instance);
        watchPinnedHeader(instance);
        instance.diagnostics = { epoch: epoch, packs: [], latest: null, captureAvailable: false,
            repository: null, reportingError: null, storageError: null, hasStoredPacks: false,
            preview: null, previewVersion: 0, reviewVersion: 0,
            listVersion: 0, listPending: false, listAgain: false, busy: false, destinationPending: false, repositorySaving: false,
            refreshSignature: null };
        feedbackMessage(instance.view.querySelector('.diagnosticsRepositorySaveStatus'), '');
        instance.view.querySelector('.diagnosticsPackWarning').hidden = true;
        instance.view.querySelector('.diagnosticsPublic').checked = false;
        instance.view.querySelector('.diagnosticsPacks').value = '';
        instance.view.querySelector('.diagnosticsRepository').textContent = localizedText("inline.ca184496974204a0bd3f", 'Unavailable');
        diagnosticsClearPreview(instance);
        diagnosticsMessage(instance, '');
        diagnosticsLoad(instance);
        instance.view.querySelector('.optionalChecksRun').disabled = !!instance.optionalChecking;
        instance.view.querySelector('.artworkUpload').disabled = true;
        instance.view.querySelector('.artworkFile').disabled = true;
        if (instance.artworkBusy) pollArtwork(instance, epoch);
        showLibraryArtwork(instance.view);
        instance.refreshDefaultPending = true;
        instance.refreshSection.open = false;
        instance.selectionDeletionPending = false;
        setRefreshOutcome(instance, '', localizedText("inline.180119be630b89597195", 'status unavailable'));
        clearCleanupPreview(instance);
        instance.view.querySelector('.cleanupError').textContent = '';
        feedbackMessage(instance.view.querySelector('.refreshStatus'), localizedText("inline.8b677d754bdff65c9c49", 'Reading refresh status...'));
        instance.view.querySelector('.refreshError').textContent = '';
        instance.view.querySelector('.catalogRefreshPrompt').hidden = true;
        instance.view.querySelector('.catalogRefreshPrompt').textContent = '';
        instance.view.querySelector('.stationDeletionNotice').hidden = true;
        instance.view.querySelector('.stationDeletionNotice').textContent = '';
        closeChannelScheduleDialog(instance);
        instance.channelScheduleChecks.clear();
        instance.channelScheduleErrors.clear();
        scheduleFeedback(instance, '.scheduleCheckStatus', '');
        scheduleFeedback(instance, '.scheduleSaveStatus', '');
        instance.view.querySelector('.scheduleChanges').hidden = true;
        instance.view.querySelector('.scheduleSaveControls').hidden = true;
        instance.view.querySelector('.refreshFailureLog').textContent = '';
        instance.view.querySelector('.refreshFailureLog').hidden = true;
        instance.view.querySelector('.refreshLogMessage').textContent = '';
        instance.refreshLogAction = null;
        instance.refreshResponseAction = null;
        clearResponsePreview(instance);
        instance.config = null;
        instance.refreshStatus = null;
        renderOptionalChecks(instance, null);
        instance.view.querySelector('.tuneInReadiness').hidden = true;
        instance.view.querySelector('.settingsChangeNotice').hidden = true;
        instance.view.querySelector('.libraryLanguageRefreshNotice').hidden = true;
        instance.setupControlsReady = false;
        instance.selectorErrors.clear();
        instance.settingsLocked = undefined;
        instance.lockError = '';
        instance.loadingConfig = true;
        if (instance.artworkVerificationError)
            feedbackMessage(instance.view.querySelector('.artworkUploadMessage'), instance.artworkVerificationError, true);
        recoverArtwork(instance, epoch);
        lockSettingsOnOpen(instance, epoch);
        editing(instance);
        refreshControls(instance, false);
        pollStatus(instance, epoch);
        loading.show();
        return ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            if (epoch !== instance.viewEpoch) return;
            instance.config = config;
            diagnosticsSetDestination(instance, config.DiagnosticsIssueRepository);
            instance.savedFilteringConfig = JSON.parse(JSON.stringify(config));
            renderCatalogRefreshPrompt(instance);
            instance.refreshSchedules = new Map((config.RefreshSchedules || []).map(function (schedule) {
                return [schedule.Category, schedule.IntervalHours];
            }));
            renderScheduleChanges(instance);
            instance.refreshCategoryRows.forEach(function (row, category) {
                row.schedule.value = String(instance.refreshSchedules.get(category) || 0);
            });
            var view = instance.view;
            view.querySelector('.txtUsername').value = config.Username || '';
            view.querySelector('.txtLatLon').value = config.LatLon || '';
            view.querySelector('.apiRequestIntervalSeconds').value =
                config.ApiRequestIntervalSeconds == null ? 3 : Math.min(config.ApiRequestIntervalSeconds, 30);
            view.querySelector('.maximumSimultaneousCatalogRequests').value =
                config.MaximumSimultaneousCatalogRequests == null ? 2 : config.MaximumSimultaneousCatalogRequests;
            view.querySelector('.maximumRateLimitWaitMinutes').value =
                config.MaximumRateLimitWaitMinutes == null ? 15 : config.MaximumRateLimitWaitMinutes;
            view.querySelector('.maximumConsecutiveRateLimitRetries').value =
                config.MaximumConsecutiveRateLimitRetries == null ? 6 : config.MaximumConsecutiveRateLimitRetries;
            view.querySelector('.enableForbiddenRetries').checked = config.EnableForbiddenRetries !== false;
            view.querySelector('.maximumForbiddenRetries').value =
                config.MaximumForbiddenRetries == null ? 10 : config.MaximumForbiddenRetries;
            view.querySelector('.importDeadlineHours').value =
                config.ImportDeadlineHours == null ? 24 : config.ImportDeadlineHours;
            view.querySelector('.discoveryDeadlineHours').value =
                config.DiscoveryDeadlineHours == null ? 12 : config.DiscoveryDeadlineHours;
            view.querySelector('.maxStationCount').value =
                config.MaxStationCountUnlimited === true ? '' :
                    config.MaxStationCount === undefined ? 1000 : config.MaxStationCount == null ? '' : config.MaxStationCount;
            view.querySelector('.traversalDepthLimit').value =
                config.TraversalDepthLimit == null ? 10 : config.TraversalDepthLimit;
            view.querySelector('.podcastEpisodeOrder').value = config.PodcastEpisodeOrder || 'Latest';
            view.querySelector('.libraryLanguage').value = config.LibraryLanguage || 'en';
            view.querySelector('.enableCatalogIdentityDiagnostics').checked = config.EnableCatalogIdentityDiagnostics === true;
            view.querySelector('.captureCatalogErrorResponse').checked = config.CaptureCatalogErrorResponse === true;
            view.querySelector('.verifyStoredLibraryAfterImport').checked = config.VerifyStoredLibraryAfterImport === true;
            view.querySelector('.storedLibraryObservationSeconds').value =
                config.StoredLibraryObservationSeconds == null ? 90 : config.StoredLibraryObservationSeconds;
            view.querySelector('.allowDirectHlsPlayback').checked = config.AllowDirectHlsPlayback === true;
            view.querySelector('.hideRegionalGenres').checked = config.HideRegionalGenres !== false;
            view.querySelector('.includeMusicSubgenres').checked = config.IncludeMusicSubgenres !== false;
            view.querySelector('.allowPartialCatalogImport').checked = config.AllowPartialCatalogImport !== false;
            view.querySelector('.enableOverlappedCategoryDiscovery').checked = config.EnableOverlappedCategoryDiscovery === true;
            instance.discoveryRiskAccepted = config.EnableDiscoveryProgressiveImport === true &&
                config.DiscoveryImportRiskVersion === 2 && !!config.DiscoveryImportRiskAcceptedUtc;
            view.querySelector('.discoveryRiskUpgradeNotice').hidden =
                config.EnableDiscoveryProgressiveImport !== true || instance.discoveryRiskAccepted;
            view.querySelector('.enableDiscoveryProgressiveImport').checked = instance.discoveryRiskAccepted;
            progressiveSettings.forEach(function (setting) {
                view.querySelector(setting[1]).value = config[setting[0]] == null ? setting[3] : config[setting[0]];
            });
            showProgressivePacing(instance);
            var hasRegions = (config.LocalCities || []).some(function (item) {
                return item && item.Enabled !== false && /^r[1-9][0-9]{0,9}$/.test(item.Id);
            });
            var ambiguous = !config.LocalRadioSource && config.UseCoordinates && hasRegions;
            var localSource = normalizeLocalSource(config.LocalRadioSource);
            view.querySelector('.localSource').value = config.LocalRadioSource
                ? (localSource === 'cities' ? 'regions' : localSource)
                : (ambiguous ? '' : config.UseCoordinates ? 'coordinates' : hasRegions ? 'regions' : '');
            view.querySelector('.configurationCompleted').checked = config.SchemaVersion === 1 ?
                !!config.ConfigurationCompleted : config.SchemaVersion === 0 || config.SchemaVersion == null;
            var saved = config.SettingsSaved === true || (config.SettingsSaved == null && config.SchemaVersion === 1);
            instance.setupSaved = saved;
            instance.setupDirty = false;
            showSaveHistory(instance, saved, saved && !configurationRequired(config));
            var list = view.querySelector('.categories');
            list.textContent = '';
            categories.forEach(function (spec) {
                var row = document.createElement('div');
                var control = checkbox(categoryLabel(spec[1]), !!config[spec[0]], function () { setupChanged(instance); });
                control.input.setAttribute('data-category', spec[0]);
                row.appendChild(control.label);
                list.appendChild(row);
            });
            var pickerList = view.querySelector('.selectors');
            pickerList.textContent = '';
            selectors.forEach(function (spec) {
                pickerList.appendChild(createSelector(instance, spec, !saved));
            });
            instance.setupControlsReady = true;
            renderReadiness(instance);
            $(view).trigger('create');
            message(instance, browsingStatus(config) + (ambiguous && config.EnableLocalRadio ?
                localizedText("inline.5dfd9d54d0b92e9890be", ' Local Radio is disabled until you choose one source and save.') : ''), configurationRequired(config), false);
        }).catch(function (error) {
            if (epoch !== instance.viewEpoch) return;
            instance.config = null;
            console.error('Unable to load TuneIn configuration.', error);
            Dashboard.alert(localizedText("inline.9fc479278cac7b279e97", 'Unable to load TuneIn configuration.'));
            message(instance, localizedText("inline.a90dd60803f188baa799", 'Unable to load plugin configuration. Check administrator access and reopen this page.'));
        }).then(function () {
            if (epoch !== instance.viewEpoch) return;
            instance.loadingConfig = false;
            refreshControls(instance, instance.refreshAvailable);
            loading.hide();
        });
    }

    View.prototype.onResume = function () {
        var instance = this;
        var args = arguments;
        var generation = instance.localizationGeneration = (instance.localizationGeneration || 0) + 1;
        if (!localization) return resumeView.apply(instance, args);
        return loadLocalization(instance, generation).then(function (ready) {
            if (ready) return resumeView.apply(instance, args);
        });
    };

    View.prototype.onPause = function () {
        this.localizationGeneration = (this.localizationGeneration || 0) + 1;
        stopHeroMotion(this);
        this.viewEpoch = (this.viewEpoch || 0) + 1;
        this.refreshAnnouncementKey = null;
        this.view.querySelector('.refreshAnnouncement').textContent = '';
        this.artworkPreflightGeneration = (this.artworkPreflightGeneration || 0) + 1;
        this.artworkPreflight = false;
        this.refreshVisible = false;
        stopPinnedHeader(this);
        if (this.diagnostics) diagnosticsResetReview(this);
        var diagnosticsDialog = this.view.querySelector('.diagnosticsDeleteDialog');
        if (diagnosticsDialog.open) diagnosticsDialog.close();
        var guide = this.view.querySelector('.tuneInAdvancedGuide');
        if (guide.open) guide.close();
        ['Artwork', 'Filtering', 'Refresh', 'Deletion'].forEach(function (name) {
            var dialog = this.view.querySelector('#tuneIn' + name + 'Guide');
            if (dialog.open) dialog.close();
        }, this);
        var discoveryRisk = this.view.querySelector('.discoveryRiskDialog');
        if (discoveryRisk.open) discoveryRisk.close();
        this.backupRequest = null;
        this.backupStarting = false;
        clearCleanupPreview(this);
        this.refreshRecovery = null;
        var dialog = this.view.querySelector('.tuneInRefreshRecoveryDialog');
        if (dialog.open) dialog.close();
        closeChannelScheduleDialog(this);
        clearTimeout(this.refreshTimer);
        clearTimeout(this.artworkTimer);
        if (this.artworkRecovery) {
            this.artworkRecovery = null;
            this.artworkOperation = null;
            this.artworkBusy = false;
        }
        this.artworkSelectedFile = null;
        var artworkVerifyDialog = this.view.querySelector('.artworkVerifyDialog');
        if (artworkVerifyDialog.open) artworkVerifyDialog.close();
        var artworkStorageDialog = this.view.querySelector('.artworkStorageDialog');
        if (artworkStorageDialog.open) artworkStorageDialog.close();
        var artworkConfirmDialog = this.view.querySelector('.artworkConfirmDialog');
        if (artworkConfirmDialog.open) artworkConfirmDialog.close();
        var artworkRefreshDialog = this.view.querySelector('.artworkRefreshDialog');
        if (artworkRefreshDialog.open) artworkRefreshDialog.close();
        this.view.querySelector('.refreshFailureLog').textContent = '';
        this.view.querySelector('.refreshFailureLog').hidden = true;
        this.view.querySelector('.refreshLogMessage').textContent = '';
        this.refreshLogAction = null;
        this.refreshResponseAction = null;
        clearResponsePreview(this);
        if (this.loadingConfig || this.saving) {
            this.loadingConfig = false;
            loading.hide();
        }
        if (BaseView.prototype.onPause) return BaseView.prototype.onPause.apply(this, arguments);
    };
    return View;
});
