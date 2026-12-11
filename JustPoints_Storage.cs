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
        private const string DataFileName = "data.txt";
        private const string LegacySaveFileName = "JustPointsData.txt";
        private const string FileMarker = "#JustPoints v1.0";
        private const string CampaignIdPrefix = "CampaignId|";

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

        private static string GetDataFilePath(string campaignId)
        {
            string folder = GetCampaignFolder(campaignId);
            return folder == null ? null : Path.Combine(folder, DataFileName);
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

                string filePath = GetDataFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(filePath)) return;

                if (!File.Exists(filePath))
                    MigrateLegacyIfAny(currentCampaignId, filePath);

                if (!File.Exists(filePath))
                {
                    JustPointsLogger.Info($"LoadData: No existing data file at '{filePath}' (new campaign or first run).");
                    return;
                }

                string[] lines = File.ReadAllLines(filePath);
                if (lines.Length < 1) return;

                if (!string.Equals(lines[0].Trim(), FileMarker, StringComparison.Ordinal))
                {
                    JustPointsLogger.Warn($"LoadData: Invalid file marker '{lines[0]}' in '{filePath}'.");
                    return;
                }

                int dataStart = 1;
                if (lines.Length >= 2 && lines[1].StartsWith(CampaignIdPrefix, StringComparison.Ordinal))
                {
                    string storedId = lines[1].Substring(CampaignIdPrefix.Length);
                    if (!string.Equals(storedId, currentCampaignId, StringComparison.Ordinal))
                    {
                        JustPointsLogger.Warn($"LoadData: CampaignId mismatch in '{filePath}' (expected '{currentCampaignId}', found '{storedId}').");
                        return;
                    }
                    dataStart = 2;
                }

                for (int i = dataStart; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] parts = line.Split('|');
                    if (parts.Length < 3) continue;

                    string type = parts[0];
                    string heroId = parts[1];
                    string value = parts[2];
                    if (string.IsNullOrEmpty(heroId)) continue;

                    switch (type)
                    {
                        case "Kills":
                            if (int.TryParse(value, out int kills))
                                settings.SetKillsForHeroById(heroId, kills);
                            break;
                        case "KO":
                            if (int.TryParse(value, out int ko))
                                settings.SetKnockoutsForHeroById(heroId, ko);
                            break;
                        case "Focus":
                            if (int.TryParse(value, out int fk))
                                settings.SetKillsForFocusById(heroId, fk);
                            break;
                        case "Attr":
                            if (int.TryParse(value, out int ak))
                                settings.SetKillsForAttributeById(heroId, ak);
                            break;
                    }
                }

                JustPointsLogger.Info(
                    $"LoadData completed from '{filePath}': " +
                    $"Kills=[{FormatDict(settings.GetAllKills())}], " +
                    $"KO=[{FormatDict(settings.GetAllKnockouts())}], " +
                    $"Focus=[{FormatDict(settings.GetAllKillsForFocus())}], " +
                    $"Attr=[{FormatDict(settings.GetAllKillsForAttribute())}]");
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

                string filePath = GetDataFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(filePath)) return;

                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var lines = new List<string>
                {
                    FileMarker,
                    CampaignIdPrefix + currentCampaignId
                };

                foreach (var kvp in settings.GetAllKills())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Kills|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKnockouts())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"KO|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKillsForFocus())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Focus|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKillsForAttribute())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Attr|{kvp.Key}|{kvp.Value}");

                AtomicWriteAllLines(filePath, lines);

                JustPointsLogger.Info(
                    $"SaveData completed to '{filePath}': " +
                    $"Kills=[{FormatDict(settings.GetAllKills())}], " +
                    $"KO=[{FormatDict(settings.GetAllKnockouts())}], " +
                    $"Focus=[{FormatDict(settings.GetAllKillsForFocus())}], " +
                    $"Attr=[{FormatDict(settings.GetAllKillsForAttribute())}]");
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

                var killsDict = settings.GetAllKills();
                var koDict = settings.GetAllKnockouts();
                var focusDict = settings.GetAllKillsForFocus();
                var attrDict = settings.GetAllKillsForAttribute();

                var staleKills = killsDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleKills) killsDict.Remove(id);

                var staleKo = koDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleKo) koDict.Remove(id);

                var staleFocus = focusDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleFocus) focusDict.Remove(id);

                var staleAttr = attrDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleAttr) attrDict.Remove(id);

                int totalRemoved = staleKills.Count + staleKo.Count + staleFocus.Count + staleAttr.Count;
                if (totalRemoved > 0)
                {
                    JustPointsLogger.Info($"CleanupStaleHeroes removed {totalRemoved} stale entries.");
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
        private static void MigrateLegacyIfAny(string campaignId, string newPath)
        {
            try
            {
                if (File.Exists(newPath)) return;
                string folder = GetCampaignFolder(campaignId);
                if (folder == null) return;
                string flatPath = Path.Combine(DataFolder, SanitizeFolderName(campaignId) + ".txt");
                if (TryCopyLegacyWithMatchingId(flatPath, campaignId, newPath))
                {
                    JustPointsLogger.Info($"Migrated legacy flat file '{flatPath}' -> '{newPath}'.");
                    try { File.Delete(flatPath); } catch { }
                    return;
                }
                string legacyPath = Path.Combine(DataFolder, LegacySaveFileName);
                if (TryCopyLegacyWithMatchingId(legacyPath, campaignId, newPath))
                {
                    JustPointsLogger.Info($"Migrated legacy unified file '{legacyPath}' -> '{newPath}'.");
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("MigrateLegacyIfAny", ex);
            }
        }
        private static bool TryCopyLegacyWithMatchingId(string legacyPath, string campaignId, string newPath)
        {
            try
            {
                if (string.IsNullOrEmpty(legacyPath) || !File.Exists(legacyPath)) return false;
                string[] lines = File.ReadAllLines(legacyPath);
                if (lines.Length < 2) return false;
                if (!string.Equals(lines[0].Trim(), FileMarker, StringComparison.Ordinal)) return false;
                if (!lines[1].StartsWith(CampaignIdPrefix, StringComparison.Ordinal)) return false;
                string storedId = lines[1].Substring(CampaignIdPrefix.Length);
                if (!string.Equals(storedId, campaignId, StringComparison.Ordinal)) return false;
                string dir = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                AtomicWriteAllLines(newPath, lines);
                return true;
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("TryCopyLegacyWithMatchingId", ex);
                return false;
            }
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
        private static string FormatDict(Dictionary<string, int> dict)
        {
            if (dict == null || dict.Count == 0) return "empty";
            return string.Join(", ", dict.Select(kvp => $"{kvp.Key}:{kvp.Value}"));
        }
        private static void AtomicWriteAllLines(string path, IEnumerable<string> lines)

        {
            try
            {
                string tmp = path + ".tmp";
                File.WriteAllLines(tmp, lines);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"AtomicWriteAllLines({path})", ex);
            }
        }
    }
}