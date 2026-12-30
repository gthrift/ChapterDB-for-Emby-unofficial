define([], function () {
    'use strict';

    // The same tab bar is set up in items.js.
    function showTabs(view, index) {
        function url(name) { return Dashboard.getConfigurationPageUrl(name); }
        var links = view.querySelector('.cdbLinks');
        links.querySelector('a').href = url(links.querySelector('a').getAttribute('data-page'));
        // Emby's tab bar is internal to its web app. If it ever goes away, the plain link takes over.
        var fallback = setTimeout(function () { links.classList.remove('hide'); }, 2000);
        require(['mainTabsManager'], function (tabs) {
            (tabs.default || tabs).setTabs(view, index, function () {
                return [
                    { href: url('chapterdb'), name: 'Settings' },
                    { href: url('chapterdbitems'), name: 'Movies &amp; TV shows' }
                ];
            });
            clearTimeout(fallback);
            links.classList.add('hide');
        });
    }

    return function (view) {
        var form = view.querySelector('form');
        var status = view.querySelector('.cdbStatus');
        var libraries = view.querySelector('.cdbLibraries .checkboxList');
        var save = form.querySelector('button[type=submit]');

        function fields() { return Array.prototype.slice.call(form.querySelectorAll('[name]')); }

        function boxes() { return Array.prototype.slice.call(libraries.querySelectorAll('input')); }

        function showLibraries(list, excluded) {
            libraries.textContent = '';
            view.querySelector('.cdbLibraries').classList.toggle('hide', !list.length);
            list.forEach(function (library) {
                var label = document.createElement('label');
                var box = document.createElement('input', { is: 'emby-checkbox' });
                box.setAttribute('is', 'emby-checkbox');
                box.type = 'checkbox';
                box.value = library.Id;
                box.checked = excluded.indexOf(library.Id) !== -1;
                var name = document.createElement('span');
                name.textContent = library.Name;
                label.appendChild(box);
                label.appendChild(name);
                libraries.appendChild(label);
            });
        }

        function load(statusOnly) {
            return ApiClient.getJSON(ApiClient.getUrl('ChapterDB/Settings')).then(function (page) {
                status.textContent = page.Status;
                if (statusOnly) return;
                fields().forEach(function (field) {
                    var value = page.Settings[field.name];
                    if (field.type === 'checkbox') field.checked = value === true;
                    else field.value = value == null ? '' : value;
                });
                showLibraries(page.Libraries, (page.Settings.ExcludedLibraries || '').split(','));
                save.disabled = false;
            }, function () {
                // Saving now would overwrite the settings with an empty form.
                if (!statusOnly) save.disabled = true;
                status.textContent = 'Could not load the settings. Reload the page to try again.';
            });
        }

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            var settings = {};
            fields().forEach(function (field) {
                settings[field.name] = field.type === 'checkbox' ? field.checked : field.type === 'number' ? parseInt(field.value, 10) : field.value;
            });
            settings.ExcludedLibraries = boxes().filter(function (b) { return b.checked; }).map(function (b) { return b.value; }).join(',');

            save.disabled = true;
            ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('ChapterDB/Settings'),
                data: JSON.stringify(settings),
                contentType: 'application/json'
            }).then(function () {
                save.disabled = false;
                Dashboard.processPluginConfigurationUpdateResult();
                load(true);
            }, function () {
                save.disabled = false;
                Dashboard.alert('The settings were not saved. Check the values and the server log.');
            });
        });

        view.addEventListener('viewshow', function () {
            showTabs(view, 0);
            load(false);
        });
    };
});
