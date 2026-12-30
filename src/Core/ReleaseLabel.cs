// Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
// using System;
// using System.IO;
// using System.Linq;
// using System.Text.RegularExpressions;
//
// namespace Emby.Plugin.ChapterDB.Core
// {
//     /// <summary>Derives a coarse source and edition label from the file name. The name itself is never sent.</summary>
//     public static class ReleaseLabel
//     {
//         private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
//         private static readonly Regex Anchor = new Regex(@"\b(19|20)\d\d\b|\bs\d{1,3}e\d{1,4}\b|\b\d{1,2}x\d{1,3}\b", Options);
//
//         private static readonly (string Pattern, string Label)[] Sources =
//         {
//             (@"\b(blu ?ray|bdrip|brrip|bdremux|remux|bdmv|bd25|bd50)\b", "bluray"),
//             (@"\bweb ?rip\b", "webrip"),
//             (@"\b(web ?dl|web|amzn|nf|dsnp|hmax|atvp|hulu|pcok|itunes)\b", "web-dl"),
//             (@"\b(hdtv|pdtv|dsr|tvrip|hdtvrip)\b", "tv"),
//             (@"\b(dvd|dvdrip|dvd5|dvd9)\b", "dvd")
//         };
//
//         private static readonly (string Pattern, string Label)[] Editions =
//         {
//             (@"\b(directors? cut|dc)\b", "Director's Cut"),
//             (@"\bfinal cut\b", "Final Cut"),
//             (@"\bextended\b", "Extended"),
//             (@"\bultimate\b", "Ultimate"),
//             (@"\bunrated\b", "Unrated"),
//             (@"\buncut\b", "Uncut"),
//             (@"\btheatrical\b", "Theatrical"),
//             (@"\bspecial edition\b", "Special Edition"),
//             (@"\bimax\b", "IMAX")
//         };
//
//         public static (string Source, string Edition) Derive(string path)
//         {
//             var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
//             var file = parts.Length > 0 ? Tail(Path.GetFileNameWithoutExtension(parts[parts.Length - 1])) : "";
//             var folder = parts.Length > 1 ? Tail(parts[parts.Length - 2]) : "";
//             var source = Match(Sources, file) ?? Match(Sources, folder);
//             if (source == "bluray" && Regex.IsMatch(file + " " + folder, @"\b(uhd|2160p|4k)\b", Options)) source = "uhd-bluray";
//             return (source, Match(Editions, file) ?? Match(Editions, folder));
//         }
//
//         /// <summary>Only words after the year or episode number count, so a title like "Web of Lies" is not a source.</summary>
//         private static string Tail(string name)
//         {
//             var clean = Regex.Replace(name.Replace("'", ""), @"[^\p{L}\p{Nd}]+", " ");
//             var last = Anchor.Matches(clean).Cast<Match>().LastOrDefault();
//             return last == null ? "" : clean.Substring(last.Index + last.Length);
//         }
//
//         private static string Match((string Pattern, string Label)[] table, string text) =>
//             table.Where(t => Regex.IsMatch(text, t.Pattern, Options)).Select(t => t.Label).FirstOrDefault();
//     }
// }
