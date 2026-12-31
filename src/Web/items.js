define([], function () {
    'use strict';

    var PAGE = 100;
    var COLUMNS = ['Type', 'Title', 'Status', 'LastChecked', 'NextCheck'];

    // The same tab bar is set up in settings.js.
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
        var find = view.querySelector.bind(view);
        var summary = find('.cdbSummary'), search = find('.cdbSearch'), type = find('.cdbType'), status = find('.cdbStatus');
        var body = find('tbody'), range = find('.cdbPaging span'), previous = find('.cdbPrevious'), next = find('.cdbNext');
        var sort = 'Title', descending = false, start = 0, latest = 0, typing;

        function showStatuses(list) {
            var chosen = status.value;
            var names = list.map(function (s) { return s.Status; });
            // Keep the chosen one, so the list does not change under the user when its last item moves on.
            if (chosen && names.indexOf(chosen) === -1) list = list.concat({ Status: chosen, Count: 0 });
            while (status.options.length > 1) status.remove(1);
            list.forEach(function (s) { status.add(new Option(s.Status + ' (' + s.Count.toLocaleString() + ')', s.Status)); });
            status.value = chosen;
        }

        function showRows(items) {
            var words = search.value.trim().toLowerCase();
            body.textContent = '';
            items.forEach(function (item) {
                var row = body.insertRow();
                COLUMNS.forEach(function (column) {
                    var cell = row.insertCell();
                    if (column !== 'Status' || !item.Details) {
                        cell.textContent = item[column];
                        return;
                    }

                    var expander = document.createElement('details');
                    var label = document.createElement('summary');
                    var text = document.createElement('div');
                    label.textContent = item.Status;
                    text.className = 'cdbDetails';
                    text.textContent = item.Details;
                    expander.appendChild(label);
                    expander.appendChild(text);
                    // Show why a search found it.
                    expander.open = !!words && item.Details.toLowerCase().indexOf(words) !== -1;
                    cell.appendChild(expander);
                });
            });
        }

        function showSort() {
            Array.prototype.forEach.call(view.querySelectorAll('th button'), function (button) {
                var name = button.getAttribute('data-sort');
                button.textContent = button.textContent.replace(/ [↑↓]$/, '') + (name !== sort ? '' : descending ? ' ↓' : ' ↑');
                button.parentNode.setAttribute('aria-sort', name !== sort ? 'none' : descending ? 'descending' : 'ascending');
            });
        }

        function load() {
            var request = ++latest;
            showSort();
            ApiClient.getJSON(ApiClient.getUrl('ChapterDB/Items', {
                Type: type.value, Status: status.value, Search: search.value,
                SortBy: sort, Descending: descending, StartIndex: start, Limit: PAGE
            })).then(function (page) {
                // A slower, older answer must not replace a newer one.
                if (request !== latest) return;
                start = page.StartIndex;
                summary.textContent = page.Scanned
                    ? page.Scanned.toLocaleString() + ' scanned.'
                    : "Nothing scanned yet. Run 'Get chapters from ChapterDB' under Scheduled Tasks. Dry runs are not listed here.";
                showStatuses(page.Statuses);
                showRows(page.Items);
                range.textContent = page.Matching
                    ? (start + 1).toLocaleString() + '–' + (start + page.Items.length).toLocaleString() + ' of ' + page.Matching.toLocaleString()
                    : page.Scanned ? 'Nothing matches these filters.' : '';
                previous.disabled = start === 0;
                next.disabled = start + page.Items.length >= page.Matching;
            }, function () {
                if (request === latest) summary.textContent = 'Could not load the list. Select Refresh to try again.';
            });
        }

        function restart() { start = 0; load(); }

        search.addEventListener('input', function () {
            clearTimeout(typing);
            typing = setTimeout(restart, 300);
        });
        type.addEventListener('change', restart);
        status.addEventListener('change', restart);
        find('.cdbRefresh').addEventListener('click', load);
        previous.addEventListener('click', function () { start = Math.max(0, start - PAGE); load(); });
        next.addEventListener('click', function () { start += PAGE; load(); });
        find('thead').addEventListener('click', function (e) {
            var name = e.target.getAttribute('data-sort');
            if (!name) return;
            descending = name === sort && !descending;
            sort = name;
            restart();
        });

        view.addEventListener('viewshow', function () {
            showTabs(view, 1);
            load();
        });
    };
});
