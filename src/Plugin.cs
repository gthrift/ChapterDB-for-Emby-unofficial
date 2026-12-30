using System;
using System.Collections.Generic;
using System.IO;
using Emby.Plugin.ChapterDB.Core;
using MediaBrowser.Common;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Emby.Plugin.ChapterDB
{
    public class Plugin : BasePlugin, IHasWebPages
    {
        private readonly IApplicationHost _host;
        private readonly object _lock = new object();
        private PluginOptions _options;

        public Plugin(IApplicationHost host)
        {
            _host = host;
            Instance = this;
        }

        public static Plugin Instance { get; private set; }

        public override string Name => "ChapterDB for Emby (unofficial)";

        public override string Description => "Fills in chapter names, and optionally skip markers, from ChapterDB.";

        public override Guid Id { get; } = new Guid("5b0a5c0e-5d0c-4e0b-9f43-6b9e2a7c1d58");

        /// <summary>Two pages that link to each other as tabs, each with its script. Page names are shared by all plugins, hence the prefix.</summary>
        public IEnumerable<PluginPageInfo> GetPages() => new[]
        {
            new PluginPageInfo
            {
                Name = "chapterdb",
                // The full name does not fit the menu.
                DisplayName = "ChapterDB",
                EmbeddedResourcePath = Resource("settings.html"),
                IsMainConfigPage = true,
                // No MenuSection: that is the Advanced section of the dashboard menu.
                EnableInMainMenu = true,
                MenuIcon = "bookmarks"
            },
            Other("chapterdbsettingsjs", "settings.js"),
            Other("chapterdbitems", "items.html"),
            Other("chapterdbitemsjs", "items.js")
        };

        private static PluginPageInfo Other(string name, string file) =>
            new PluginPageInfo { Name = name, EmbeddedResourcePath = Resource(file), IsMainConfigPage = false };

        private static string Resource(string file) => typeof(Plugin).Namespace + ".Web." + file;

        /// <summary>Next to Emby's other data, not in the plugins folder, so replacing the plugin keeps it.</summary>
        public string StoreFolder => Path.Combine(_host.Resolve<IApplicationPaths>().DataPath, "chapterdb");

        private string OptionsPath => Path.Combine(_host.Resolve<IApplicationPaths>().PluginConfigurationsPath, "ChapterDB.json");

        public PluginOptions Options
        {
            get
            {
                lock (_lock)
                {
                    if (_options != null) return _options;
                    try
                    {
                        if (File.Exists(OptionsPath)) _options = _host.Resolve<IJsonSerializer>().DeserializeFromString<PluginOptions>(File.ReadAllText(OptionsPath));
                    }
                    catch (Exception ex)
                    {
                        _host.Resolve<ILogManager>().GetLogger(Name).ErrorException("Could not read the settings, using the defaults", ex);
                    }

                    return _options ?? (_options = new PluginOptions());
                }
            }
        }

        public void SaveOptions(PluginOptions options)
        {
            var saved = options.Checked();
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath));
                Files.Write(OptionsPath, _host.Resolve<IJsonSerializer>().SerializeToString(saved));
                _options = saved;
            }
        }
    }
}
