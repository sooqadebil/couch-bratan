using System;
using System.Collections.Generic;
using System.Linq;

namespace CouchBratan.Core
{
    public class LibraryItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        /// <summary>game | site</summary>
        public string Kind { get; set; } = "game";
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public string Args { get; set; } = "";
        public string WorkDir { get; set; } = "";
        public bool RunAsAdmin { get; set; }
        public string WatchProcess { get; set; } = "";
        public int SteamAppId { get; set; }
        /// <summary>ID игры на SteamGridDB (steamgriddb.com/game/ID); 0 — искать автоматически.</summary>
        public int SgdbId { get; set; }
        public string SteamInstallDir { get; set; } = "";
        public string Url { get; set; } = "";
        public string Cover { get; set; } = "";
        public string Hero { get; set; } = "";
        public string Logo { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Color { get; set; } = "";
        public bool Favorite { get; set; }
        public bool Hidden { get; set; }
        public int Order { get; set; }
        public DateTime Added { get; set; } = DateTime.Now;
        public DateTime? LastPlayed { get; set; }

        public bool OverrideTv { get; set; }
        public int OvWidth { get; set; } = 3840;
        public int OvHeight { get; set; } = 2160;
        public int OvHz { get; set; } = 60;
        /// <summary>keep | on | off</summary>
        public string OvHdr { get; set; } = "keep";

        public bool IsSite => Kind == "site";
        public bool IsSteam => SteamAppId > 0;
    }

    public class LibraryData
    {
        public List<LibraryItem> Items { get; set; } = new List<LibraryItem>();
        public bool Seeded { get; set; }
        public List<int> SeenSteamApps { get; set; } = new List<int>();
    }

    public static class Library
    {
        public static LibraryData Data { get; private set; } = new LibraryData();
        public static event Action Changed;

        public static void Load()
        {
            Data = JsonStore.Load<LibraryData>(AppPaths.LibraryFile);
            Data.Items ??= new List<LibraryItem>();
            Data.SeenSteamApps ??= new List<int>();
            if (!Data.Seeded)
            {
                Data.Seeded = true;
                Data.Items.Add(new LibraryItem
                {
                    Kind = "site",
                    Name = "YouTube",
                    Url = "https://www.youtube.com/",
                    Color = "#FF0033",
                    Order = 0,
                });
                Save();
            }
        }

        public static void Save()
        {
            JsonStore.Save(AppPaths.LibraryFile, Data);
            Changed?.Invoke();
        }

        public static IEnumerable<LibraryItem> Games => Data.Items.Where(i => !i.IsSite);
        public static IEnumerable<LibraryItem> Sites => Data.Items.Where(i => i.IsSite);

        public static LibraryItem Find(string id) => Data.Items.FirstOrDefault(i => i.Id == id);

        public static void Add(LibraryItem item)
        {
            var same = Data.Items.Where(i => i.Kind == item.Kind).ToList();
            item.Order = same.Count == 0 ? 0 : same.Max(i => i.Order) + 1;
            Data.Items.Add(item);
            Save();
        }

        public static void Remove(LibraryItem item)
        {
            Data.Items.Remove(item);
            Save();
        }

        public static void Normalize(string kind)
        {
            int n = 0;
            foreach (var i in Data.Items.Where(x => x.Kind == kind).OrderBy(x => x.Order)) i.Order = n++;
        }

        /// <summary>Меняет местами порядок двух элементов одного типа.</summary>
        public static void Swap(LibraryItem a, LibraryItem b)
        {
            if (a == null || b == null || a.Kind != b.Kind) return;
            (a.Order, b.Order) = (b.Order, a.Order);
            Save();
        }

        public static void MarkPlayed(LibraryItem item)
        {
            item.LastPlayed = DateTime.Now;
            Save();
        }
    }
}
