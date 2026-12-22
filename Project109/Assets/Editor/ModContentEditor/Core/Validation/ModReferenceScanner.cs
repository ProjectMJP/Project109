using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Workspace;

namespace Project109.ModContentEditor.Core.Validation
{
    public sealed class ReferenceHit
    {
        public string ModId { get; }
        public string FilePath { get; }
        public string RelativePath { get; }
        public int LineNumber { get; }
        public string LineSnippet { get; }
        public string Category { get; }

        public ReferenceHit(string modId, string filePath, string relativePath, int lineNumber, string lineSnippet, string category)
        {
            ModId = modId;
            FilePath = filePath;
            RelativePath = relativePath;
            LineNumber = lineNumber;
            LineSnippet = lineSnippet;
            Category = category;
        }
    }

    public sealed class BattleUnitReference
    {
        public string BattleId { get; }
        public string ModId { get; }
        public string FilePath { get; }
        public bool InMonsterNames { get; set; }
        public bool InRequiredMonsters { get; set; }

        public BattleUnitReference(string battleId, string modId, string filePath)
        {
            BattleId = battleId;
            ModId = modId;
            FilePath = filePath;
        }
    }

    /// <summary>
    /// 카드/유닛 ID 삭제 및 변경(Rename) 전 전체 모드 레이어의 Lua·YAML 교차 참조처를 전수 스캔합니다.
    /// </summary>
    public sealed class ModReferenceScanner
    {
        private static readonly string[] CardLuaFolders = { "Enemies", "NPCs", "Cards", "Relics", "Choices" };
        private static readonly string[] CardYamlFolders = { "StarterKits", "CardUpgrades", "Dialogues", "Interactables", "DropTables" };

        private static readonly string[] UnitLuaFolders = { "Enemies", "NPCs", "Cards" };
        private static readonly string[] UnitYamlFolders = { "Battles" };

        private static readonly Regex QuotedStringRegex =
            new Regex("\"([^\"\\\\\\r\\n]+)\"|'([^'\\\\\\r\\n]+)'", RegexOptions.Compiled);

        private readonly ModWorkspaceRepository _repo;
        private IModFileSystem Fs => _repo.FileSystem;

        public ModReferenceScanner(ModWorkspaceRepository repo)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
        }

        public List<ReferenceHit> ScanCardReferences(string cardId)
        {
            var hits = new List<ReferenceHit>();
            if (string.IsNullOrEmpty(cardId)) return hits;

            for (int i = 0; i < _repo.Layers.Count; i++)
            {
                ModLayerInfo layer = _repo.Layers[i];
                ScanFolders(layer, "Scripts", CardLuaFolders, "*.lua", cardId, hits);
                ScanFolders(layer, "YAML", CardYamlFolders, "*.yaml", cardId, hits);
            }

            return hits;
        }

        public List<ReferenceHit> ScanUnitReferences(string unitId)
        {
            var hits = new List<ReferenceHit>();
            if (string.IsNullOrEmpty(unitId)) return hits;

            for (int i = 0; i < _repo.Layers.Count; i++)
            {
                ModLayerInfo layer = _repo.Layers[i];
                ScanFolders(layer, "YAML", UnitYamlFolders, "*.yaml", unitId, hits);
                ScanFolders(layer, "Scripts", UnitLuaFolders, "*.lua", unitId, hits);
            }

            return hits;
        }

        /// <summary>
        /// 유닛 AI Lua 본문에서 알려진 카드 ID와 일치하는 문자열 리터럴을 추출합니다.
        /// </summary>
        public List<string> ExtractCardIdsFromUnitLua(string modId, string unitId, ISet<string> knownCardIds)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(unitId) || knownCardIds == null || knownCardIds.Count == 0)
            {
                return found;
            }

            string luaPath = _repo.ResolveUnitLuaPath(modId, unitId, out bool exists);
            if (!exists) return found;

            string text = Fs.ReadAllText(luaPath);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            MatchCollection matches = QuotedStringRegex.Matches(text);
            for (int i = 0; i < matches.Count; i++)
            {
                string literal = matches[i].Groups[1].Success
                    ? matches[i].Groups[1].Value
                    : matches[i].Groups[2].Value;
                if (!string.IsNullOrEmpty(literal) && knownCardIds.Contains(literal) && seen.Add(literal))
                {
                    found.Add(literal);
                }
            }

            return found;
        }

        /// <summary>
        /// 지정한 유닛 ID를 포함하는 모든 YAML/Battles/*.yaml 목록과 포함 섹션(monsterNames / requiredMonsters)을 반환합니다.
        /// </summary>
        public List<BattleUnitReference> FindBattlesReferencingUnit(string unitId)
        {
            var refs = new List<BattleUnitReference>();
            if (string.IsNullOrEmpty(unitId)) return refs;

            for (int i = 0; i < _repo.Layers.Count; i++)
            {
                ModLayerInfo layer = _repo.Layers[i];
                string battlesDir = Path.Combine(layer.RootPath, "YAML", "Battles");
                string[] files = Fs.GetFiles(battlesDir, "*.yaml", recursive: true);

                for (int f = 0; f < files.Length; f++)
                {
                    string file = files[f];
                    string[] lines = SplitLines(Fs.ReadAllText(file));
                    bool inMonsterNames = false;
                    bool inRequiredMonsters = false;
                    bool hitMonster = false;
                    bool hitRequired = false;

                    for (int ln = 0; ln < lines.Length; ln++)
                    {
                        string raw = lines[ln];
                        string trimmed = raw.Trim();
                        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#")) continue;

                        if (!char.IsWhiteSpace(raw[0]))
                        {
                            inMonsterNames = trimmed.StartsWith("monsterNames:", StringComparison.Ordinal);
                            inRequiredMonsters = trimmed.StartsWith("requiredMonsters:", StringComparison.Ordinal);
                        }

                        if (ContainsExactToken(trimmed, unitId))
                        {
                            if (inMonsterNames) hitMonster = true;
                            if (inRequiredMonsters) hitRequired = true;
                            if (!inMonsterNames && !inRequiredMonsters) hitMonster = true;
                        }
                    }

                    if (hitMonster || hitRequired)
                    {
                        var entry = new BattleUnitReference(Path.GetFileNameWithoutExtension(file), layer.ModId, file)
                        {
                            InMonsterNames = hitMonster,
                            InRequiredMonsters = hitRequired
                        };
                        refs.Add(entry);
                    }
                }
            }

            return refs;
        }

        private void ScanFolders(
            ModLayerInfo layer,
            string topDir,
            string[] subFolders,
            string pattern,
            string targetId,
            List<ReferenceHit> hits)
        {
            for (int s = 0; s < subFolders.Length; s++)
            {
                string folder = subFolders[s];
                string fullDir = Path.Combine(layer.RootPath, topDir, folder);
                string[] files = Fs.GetFiles(fullDir, pattern, recursive: true);

                for (int f = 0; f < files.Length; f++)
                {
                    string file = files[f];
                    string content = Fs.ReadAllText(file);
                    if (content.IndexOf(targetId, StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    string[] lines = SplitLines(content);
                    string relPath = MakeRelativePath(layer.RootPath, file);
                    string category = $"{topDir}/{folder}";

                    for (int ln = 0; ln < lines.Length; ln++)
                    {
                        string line = lines[ln];
                        if (!ContainsExactToken(line, targetId))
                        {
                            continue;
                        }

                        hits.Add(new ReferenceHit(
                            layer.ModId,
                            file,
                            relPath,
                            ln + 1,
                            line.Trim(),
                            category));
                    }
                }
            }
        }

        private static bool ContainsExactToken(string line, string token)
        {
            if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(token)) return false;

            int searchStart = 0;
            while (searchStart < line.Length)
            {
                int idx = line.IndexOf(token, searchStart, StringComparison.Ordinal);
                if (idx < 0) return false;

                bool leftOk = idx == 0 || IsBoundaryChar(line[idx - 1]);
                int endIdx = idx + token.Length;
                bool rightOk = endIdx >= line.Length || IsBoundaryChar(line[endIdx]);

                if (leftOk && rightOk)
                {
                    return true;
                }

                searchStart = idx + 1;
            }

            return false;
        }

        private static bool IsBoundaryChar(char c)
        {
            return c == '"' || c == '\'' || c == ':' || c == ',' || c == ' ' || c == '\t' ||
                   c == '[' || c == ']' || c == '{' || c == '}' || c == '(' || c == ')' ||
                   c == '-' || c == '#' || c == ';';
        }

        private static string[] SplitLines(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        }

        private static string MakeRelativePath(string root, string fullPath)
        {
            string normRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string normFull = Path.GetFullPath(fullPath);
            if (normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            {
                return normFull.Substring(normRoot.Length).Replace('\\', '/');
            }
            return Path.GetFileName(fullPath);
        }
    }
}
