using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;

namespace JustPoints
{
    internal static class JustPointsStorage
    {
        private const string JsonFileName = "data.json";
        private const string LegacyTxtFileName = "data.txt";
        private const string LegacyUnifiedFileName = "JustPointsData.txt";
        private const string LegacyFileMarker = "#JustPoints v1.0";
        private const string LegacyCampaignIdPrefix = "CampaignId|";

        private sealed class CampaignStorageDto
        {
            public int Version { get; set; } = 2;
            public string CampaignId { get; set; }
            public Dictionary<string, HeroCombatData> Heroes { get; set; } = new Dictionary<string, HeroCombatData>(StringComparer.Ordinal);
        }

        public static string DataFolder
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Configs", "JustPoints");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string GetCampaignFolder(string campaignId)
        {
            if (string.IsNullOrEmpty(campaignId)) return null;
            string safeId = SanitizeFolderName(campaignId);
            if (string.IsNullOrEmpty(safeId)) return null;
            return Path.Combine(DataFolder, safeId);
        }

        private static string GetJsonFilePath(string campaignId)
        {
            string folder = GetCampaignFolder(campaignId);
            return folder == null ? null : Path.Combine(folder, JsonFileName);
        }

        private static string SanitizeFolderName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (Array.IndexOf(invalid, c) >= 0 || c == '|' || c == '\\' || c == '/')
                    chars[i] = '_';
            }
            return new string(chars);
        }

        public static void LoadData()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null)
                {
                    JustPointsLogger.Warn("LoadData aborted: JustPointsSettings.Instance is null.");
                    return;
                }
                settings.ClearAllRuntimeData();

                if (Campaign.Current == null)
                {
                    JustPointsLogger.Warn("LoadData aborted: Campaign.Current is null.");
                    return;
                }

                string currentCampaignId = Campaign.Current.UniqueGameId;
                if (string.IsNullOrEmpty(currentCampaignId))
                {
                    JustPointsLogger.Warn("LoadData aborted: Campaign.UniqueGameId is empty.");
                    return;
                }

                string jsonPath = GetJsonFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(jsonPath)) return;

                if (!File.Exists(jsonPath))
                {
                    if (TryMigrateFromLegacyTxt(currentCampaignId, jsonPath, settings))
                    {
                        SaveData();
                        return;
                    }
                }

                if (!File.Exists(jsonPath))
                {
                    JustPointsLogger.Info($"LoadData: No existing data file at '{jsonPath}' (new campaign or first run).");
                    return;
                }

                string rawJson = File.ReadAllText(jsonPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(rawJson)) return;

                var dto = JsonConvert.DeserializeObject<CampaignStorageDto>(rawJson);
                if (dto == null)
                {
                    JustPointsLogger.Warn($"LoadData: Failed to deserialize '{jsonPath}'.");
                    return;
                }

                if (!string.IsNullOrEmpty(dto.CampaignId) &&
                    !string.Equals(dto.CampaignId, currentCampaignId, StringComparison.Ordinal))
                {
                    JustPointsLogger.Warn($"LoadData: CampaignId mismatch in '{jsonPath}' (expected '{currentCampaignId}', found '{dto.CampaignId}').");
                    return;
                }

                if (dto.Heroes != null)
                {
                    var allHeroData = settings.GetAllHeroData();
                    foreach (var kvp in dto.Heroes)
                    {
                        if (string.IsNullOrEmpty(kvp.Key) || kvp.Value == null) continue;
                        if (kvp.Value.TierTakedowns == null)
                            kvp.Value.TierTakedowns = new Dictionary<int, int>();
                        allHeroData[kvp.Key] = kvp.Value;
                    }
                }

                JustPointsLogger.Info($"LoadData completed from '{jsonPath}': Loaded {settings.GetAllHeroData().Count} hero record(s).");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("LoadData", ex);
            }
        }

        public static void SaveData()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || Campaign.Current == null) return;

                string currentCampaignId = Campaign.Current.UniqueGameId;
                if (string.IsNullOrEmpty(currentCampaignId)) return;

                string jsonPath = GetJsonFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(jsonPath)) return;

                string dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var dto = new CampaignStorageDto
                {
                    Version = 2,
                    CampaignId = currentCampaignId,
                    Heroes = new Dictionary<string, HeroCombatData>(settings.GetAllHeroData(), StringComparer.Ordinal)
                };

                string serialized = JsonConvert.SerializeObject(dto, Formatting.Indented);
                AtomicWriteAllText(jsonPath, serialized);

                JustPointsLogger.Info($"SaveData completed to '{jsonPath}' ({dto.Heroes.Count} hero record(s)).");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("SaveData", ex);
            }
        }

        public static void CleanupStaleHeroes(bool isGameFullyLoaded)
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null) return;

                var currentIds = GetCurrentClanMemberIds(isGameFullyLoaded);
                if (currentIds.Count == 0) return;

                var heroData = settings.GetAllHeroData();
                var staleIds = heroData.Keys.Where(id => !currentIds.Contains(id)).ToList();

                if (staleIds.Count > 0)
                {
                    foreach (string id in staleIds)
                        heroData.Remove(id);

                    JustPointsLogger.Info($"CleanupStaleHeroes removed {staleIds.Count} stale hero record(s).");
                    SaveData();
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("CleanupStaleHeroes", ex);
            }
        }

        public static void CleanupOrphanedCampaignFolders(string currentCampaignId)
        {
            try
            {
                string savesRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Game Saves");
                if (!Directory.Exists(savesRoot))
                {
                    JustPointsLogger.Warn($"CleanupOrphaned: Game Saves folder not found at '{savesRoot}'.");
                    return;
                }
                var activeCampaignIds = new HashSet<string>(StringComparer.Ordinal);
                string safeCurrentId = SanitizeFolderName(currentCampaignId);
                if (!string.IsNullOrEmpty(safeCurrentId))
                    activeCampaignIds.Add(safeCurrentId);
                string[] savFiles = Directory.GetFiles(savesRoot, "*.sav", SearchOption.AllDirectories);
                foreach (string savPath in savFiles)
                {
                    string id = ExtractUniqueGameIdFromSave(savPath);
                    if (!string.IsNullOrEmpty(id))
                        activeCampaignIds.Add(id);
                }
                JustPointsLogger.Info($"CleanupOrphaned: Scanned {savFiles.Length} save file(s), found {activeCampaignIds.Count} active CampaignId(s).");
                if (!Directory.Exists(DataFolder)) return;
                DateTime ageThreshold = DateTime.Now.AddDays(-1);
                foreach (string dir in Directory.GetDirectories(DataFolder))
                {
                    string folderName = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(folderName)) continue;
                    if (string.Equals(folderName, "Logs", StringComparison.OrdinalIgnoreCase)) continue;
                    if (activeCampaignIds.Contains(folderName)) continue;
                    DirectoryInfo di = new DirectoryInfo(dir);
                    if (di.LastWriteTime > ageThreshold)
                    {
                        JustPointsLogger.Info($"CleanupOrphaned: Keeping recent folder '{folderName}' (modified {di.LastWriteTime}).");
                        continue;
                    }
                    try
                    {
                        Directory.Delete(dir, true);
                        JustPointsLogger.Info($"CleanupOrphaned: Deleted orphaned campaign folder '{folderName}'.");
                    }
                    catch (Exception ex)
                    {
                        JustPointsLogger.Error($"CleanupOrphaned.Delete({folderName})", ex);
                    }
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("CleanupOrphanedCampaignFolders", ex);
            }
        }
        private static List<string> GetCurrentClanMemberIds(bool isGameFullyLoaded)
        {
            var result = new List<string>();

            try
            {
                if (!isGameFullyLoaded || Campaign.Current == null) return result;
                Hero mainHero;
                try { mainHero = Hero.MainHero; }
                catch { return result; }
                if (mainHero == null || mainHero.Clan == null) return result;
                foreach (var hero in mainHero.Clan.Heroes)
                {
                    if (hero != null && hero.HeroState != Hero.CharacterStates.Dead
                    && !string.IsNullOrEmpty(hero.StringId))
                        result.Add(hero.StringId);
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("GetCurrentClanMemberIds", ex);
            }
            return result;
        }
        private static bool TryMigrateFromLegacyTxt(string campaignId, string jsonPath, JustPointsSettings settings)
        {
            try
            {
                string folder = GetCampaignFolder(campaignId);
                if (folder == null) return false;
                string[] candidates =
                {
Path.Combine(folder, LegacyTxtFileName),
Path.Combine(DataFolder, SanitizeFolderName(campaignId) + ".txt"),
Path.Combine(DataFolder, LegacyUnifiedFileName)
};
                foreach (string legacyPath in candidates)
                {
                    if (!File.Exists(legacyPath)) continue;
                    string[] lines = File.ReadAllLines(legacyPath);
                    if (lines.Length < 2) continue;
                    if (!string.Equals(lines[0].Trim(), LegacyFileMarker, StringComparison.Ordinal)) continue;
                    int dataStart = 1;
                    if (lines[1].StartsWith(LegacyCampaignIdPrefix, StringComparison.Ordinal))
                    {
                        string storedId = lines[1].Substring(LegacyCampaignIdPrefix.Length);
                        if (!string.Equals(storedId, campaignId, StringComparison.Ordinal)) continue;
                        dataStart = 2;
                    }
                    bool hasExplicitStatKills = false;
                    for (int i = dataStart; i < lines.Length; i++)
                    {
                        string line = lines[i];
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        string[] parts = line.Split('|');
                        if (parts.Length < 3) continue;
                        string type = parts[0];
                        string heroId = parts[1];
                        if (string.IsNullOrEmpty(heroId)) continue;
                        if (!int.TryParse(parts[2], out int intVal)) continue;
                        var data = settings.GetOrCreateHeroDataById(heroId);
                        switch (type)
                        {
                            case "Kills": data.Kills = intVal; break;
                            case "KO": data.KO = intVal; break;
                            case "Focus": data.FocusKills = intVal; break;
                            case "Attr": data.AttrKills = intVal; break;
                            case "StatKills": data.StatKills = intVal; hasExplicitStatKills = true; break;
                            case "StatKO": data.StatKO = intVal; break;
                            case "StatBattles": data.StatBattles = intVal; break;
                            case "StatWins": data.StatWins = intVal; break;
                            case "StatLosses": data.StatLosses = intVal; break;
                            case "StatDowns": data.StatDowns = intVal; break;
                            case "StatBestBattle": data.StatBestBattle = intVal; break;
                            case "StatBestStreak": data.StatBestStreak = intVal; break;
                            case "StatCurStreak": data.StatCurStreak = intVal; break;
                        }
                    }
                    if (!hasExplicitStatKills)
                    {
                        foreach (var kvp in settings.GetAllHeroData())
                        {
                            if (kvp.Value.Kills > 0)
                                kvp.Value.StatKills = kvp.Value.Kills;
                        }
                    }
                    JustPointsLogger.Info($"Migrated legacy data from '{legacyPath}' -> '{jsonPath}'.");
                    try { File.Delete(legacyPath); } catch { }
                    return true;
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("TryMigrateFromLegacyTxt", ex);
            }
            return false;
        }
        private static string ExtractUniqueGameIdFromSave(string savPath)
        {
            try
            {
                using (var fs = new FileStream(savPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    const string marker = "\"UniqueGameId\":\"";

                    const int maxHeaderBytes = 1024 * 1024;
                    byte[] chunk = new byte[4096];
                    var sb = new StringBuilder();
                    int totalRead = 0;
                    while (totalRead < maxHeaderBytes)
                    {
                        int read = fs.Read(chunk, 0, chunk.Length);
                        if (read <= 0) break;
                        totalRead += read;
                        sb.Append(Encoding.UTF8.GetString(chunk, 0, read));
                        string current = sb.ToString();
                        int idx = current.IndexOf(marker, StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            int start = idx + marker.Length;
                            int end = current.IndexOf('"', start);
                            if (end > start)
                            {
                                string rawId = current.Substring(start, end - start);
                                return SanitizeFolderName(rawId);
                            }
                        }
                        if (current.IndexOf("}}", StringComparison.Ordinal) >= 0)
                            break;
                    }
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }
        private static void AtomicWriteAllText(string path, string content)
        {
            try
            {
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, content, Encoding.UTF8);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"AtomicWriteAllText({path})", ex);
            }
        }
    }
}