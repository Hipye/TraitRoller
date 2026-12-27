using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Klei.CustomSettings;
using ProcGen;
using UnityEngine;

namespace TraitRoller
{
    /// <summary>
    /// 挂在选图界面上的筛选执行器：分帧批量尝试种子，找到满足全部规则的种子后一次性写回。
    /// </summary>
    public sealed class TraitRollerRunner : MonoBehaviour
    {
        public ColonyDestinationSelectScreen Screen;
        public KButton RollButton;

        public bool IsRolling { get; private set; }
        private bool suppressRefreshCancel;
        private int lastShownCount;

        private const int MaxAttempts = 1000000;
        private const long FrameBudgetMs = 12;

        private sealed class RuleEval
        {
            public string WorldPath;
            public bool Force;
            public HashSet<string> Traits;
            public int MatchMode;
            public int MinCount;
            public int MaxCount;
        }

        private void OnDestroy()
        {
            TraitRollerUi.CloseDialogIfOpen();
        }

        public void ToggleRoll()
        {
            if (IsRolling)
            {
                StopRoll();
            }
            else
            {
                StartRoll();
            }
        }

        public void StopRoll()
        {
            if (!IsRolling)
            {
                return;
            }
            StopAllCoroutines();
            IsRolling = false;
            SetRollButtonText("筛选Roll");
            UnityEngine.Debug.Log("[TraitRoller] trait filter stopped");
        }

        private void StartRoll()
        {
            var cgs = CustomGameSettings.Instance;
            ClusterLayout layout = cgs != null ? cgs.GetCurrentClusterLayout() : null;
            if (layout == null)
            {
                SetRollButtonText("筛选Roll");
                UnityEngine.Debug.LogWarning("[TraitRoller] cannot get current cluster");
                return;
            }
            if (layout.fixedCoordinate != -1)
            {
                SetRollButtonText("筛选Roll");
                UnityEngine.Debug.LogWarning("[TraitRoller] fixed-coordinate cluster cannot filter seeds");
                return;
            }
            IsRolling = true;
            lastShownCount = 0;
            SetRollButtonText("搜索中...");
            StartCoroutine(RollRoutine(cgs, layout));
        }

        private IEnumerator RollRoutine(CustomGameSettings cgs, ClusterLayout layout)
        {
            TraitRollerConfig config = TraitRollerConfigStore.Current;

            // 只对当前星群里出现的星球应用规则；不存在的星球规则不阻塞筛选
            var baseWorlds = new HashSet<string>();
            for (int i = 0; i < layout.worldPlacements.Count; i++)
            {
                baseWorlds.Add(layout.worldPlacements[i].world);
            }
            var rules = new List<RuleEval>();
            for (int i = 0; i < config.WorldRules.Count; i++)
            {
                WorldRuleConfig rule = config.WorldRules[i];
                if (!rule.Enabled || string.IsNullOrEmpty(rule.WorldPath) || !baseWorlds.Contains(rule.WorldPath))
                {
                    continue;
                }
                ProcGen.World ruleWorld = SettingsCache.worlds.GetWorldData(rule.WorldPath);
                rules.Add(new RuleEval
                {
                    WorldPath = rule.WorldPath,
                    Force = rule.Force,
                    Traits = new HashSet<string>(TraitRollerRuntime.FilterValidTraits(ruleWorld, rule.Traits)),
                    MatchMode = rule.MatchMode,
                    MinCount = rule.MinCount,
                    MaxCount = rule.MaxCount
                });
            }

            HashSet<string> storyTarget = null;
            HashSet<string> storyForbidden = null;
            if (config.StoryFilterEnabled)
            {
                storyTarget = new HashSet<string>();
                if (config.StoryTraits != null)
                {
                    for (int i = 0; i < config.StoryTraits.Count; i++)
                    {
                        storyTarget.Add(config.StoryTraits[i]);
                    }
                }
                if (config.StoryMode == 1 && config.StoryForbiddenTraits != null)
                {
                    storyForbidden = new HashSet<string>();
                    for (int i = 0; i < config.StoryForbiddenTraits.Count; i++)
                    {
                        storyForbidden.Add(config.StoryForbiddenTraits[i]);
                    }
                }
            }

            bool hasMixing = TraitRollerRuntime.HasActiveWorldMixing();
            // 预留偏移空间，避免 seed + 星球索引 溢出为负数（原版会因此不生成特质）
            const int maxSeed = int.MaxValue - 1024;
            int seed = Random.Range(1, maxSeed);
            int tried = 0;
            int winner = 0;
            bool prevLog = UnityEngine.Debug.unityLogger.logEnabled;
            var sw = new Stopwatch();
            int frameCounter = 0;

            while (tried < MaxAttempts && IsRolling)
            {
                sw.Restart();
                UnityEngine.Debug.unityLogger.logEnabled = false;
                try
                {
                    while (tried < MaxAttempts && sw.ElapsedMilliseconds < FrameBudgetMs)
                    {
                        int candidate = seed;
                        tried++;
                        seed++;
                        if (seed > maxSeed)
                        {
                            seed = 1;
                        }
                        if (MatchesSeed(cgs, layout, hasMixing, candidate, rules))
                        {
                            winner = candidate;
                            break;
                        }
                    }
                }
                finally
                {
                    UnityEngine.Debug.unityLogger.logEnabled = prevLog;
                }

                if (winner != 0)
                {
                    break;
                }

                frameCounter++;
                if (frameCounter % 10 == 0 && tried != lastShownCount)
                {
                    lastShownCount = tried;
                    SetRollButtonText("停止搜索 (" + tried + ")");
                }
                yield return null;
            }

            if (winner != 0 && IsRolling)
            {
                ApplyResult(cgs, winner, storyTarget, storyForbidden);
                UnityEngine.Debug.Log("[TraitRoller] filter succeeded: seed=" + winner + ", tried=" + tried + " seeds");
            }
            else if (IsRolling)
            {
                UnityEngine.Debug.LogWarning("[TraitRoller] filter ended: tried " + tried + " seeds, no match found");
            }

            IsRolling = false;
            SetRollButtonText("筛选Roll");
        }

        private bool MatchesSeed(CustomGameSettings cgs, ClusterLayout layout, bool hasMixing, int seed, List<RuleEval> rules)
        {
            if (rules.Count == 0)
            {
                return true;
            }
            List<WorldPlacement> placements = TraitRollerRuntime.ComputePlacements(layout, seed, hasMixing);
            if (placements == null || placements.Count == 0)
            {
                return false;
            }

            for (int r = 0; r < rules.Count; r++)
            {
                RuleEval rule = rules[r];
                int firstIndex = -1;
                for (int j = 0; j < placements.Count; j++)
                {
                    if (placements[j].world == rule.WorldPath)
                    {
                        firstIndex = j;
                        break;
                    }
                }
                if (firstIndex < 0)
                {
                    // 混搭后该星球不存在，无法满足规则
                    return false;
                }

                if (rule.Force)
                {
                    // 强制模式下第一个实例会被补丁锁定为规则集合，必然满足
                    continue;
                }

                bool matched = false;
                for (int j = firstIndex; j < placements.Count; j++)
                {
                    if (placements[j].world != rule.WorldPath)
                    {
                        continue;
                    }
                    ProcGen.World world = SettingsCache.worlds.GetWorldData(placements[j].world);
                    if (world == null)
                    {
                        continue;
                    }
                    List<string> natural = GetNaturalTraits(seed + j, world);
                    if (MatchesTraits(natural, rule))
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                {
                    return false;
                }
            }
            return true;
        }

        private static List<string> GetNaturalTraits(int seedForWorld, ProcGen.World world)
        {
            bool prev = GetRandomTraitsPatch.Bypass;
            GetRandomTraitsPatch.Bypass = true;
            try
            {
                return SettingsCache.GetRandomTraits(seedForWorld, world) ?? new List<string>();
            }
            finally
            {
                GetRandomTraitsPatch.Bypass = prev;
            }
        }

        private static bool MatchesTraits(List<string> natural, RuleEval rule)
        {
            if (natural == null)
            {
                natural = new List<string>();
            }
            if (rule.MatchMode == 1)
            {
                // 子集匹配：规则特质全部出现在自然特质中（允许自然特质有额外项）
                if (rule.Traits.Count == 0)
                {
                    // 规则为空时，退化为要求自然集合为空（等价无特质）
                    return natural.Count == 0;
                }
                if (natural.Count < rule.Traits.Count)
                {
                    return false;
                }
                foreach (string expected in rule.Traits)
                {
                    if (!natural.Contains(expected))
                    {
                        return false;
                    }
                }
                return true;
            }
            if (rule.MatchMode == 2)
            {
                // 数量范围：只看特质数量，忽略具体内容
                return natural.Count >= rule.MinCount && natural.Count <= rule.MaxCount;
            }
            // 0=精确匹配
            return SetEquals(natural, rule.Traits);
        }

        private static bool SetEquals(List<string> traits, HashSet<string> expected)
        {
            if (traits == null)
            {
                return expected.Count == 0;
            }
            if (traits.Count != expected.Count)
            {
                return false;
            }
            for (int i = 0; i < traits.Count; i++)
            {
                if (!expected.Contains(traits[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private void ApplyResult(CustomGameSettings cgs, int seed, HashSet<string> storyTarget, HashSet<string> storyForbidden)
        {
            suppressRefreshCancel = true;
            try
            {
                TraitRollerRuntime.InvalidateCache();
                Screen.newGameSettingsPanel.SetSetting(CustomGameSettingConfigs.WorldgenSeed, seed.ToString());

                if (storyTarget != null && Db.Get() != null && Db.Get().Stories != null)
                {
                    bool forbidMode = TraitRollerConfigStore.Current.StoryMode == 1;
                    foreach (var story in Db.Get().Stories.resources)
                    {
                        SettingConfig storyConfig;
                        if (cgs.StorySettings == null || !cgs.StorySettings.TryGetValue(story.Id, out storyConfig))
                        {
                            continue;
                        }
                        if (forbidMode)
                        {
                            // 仅禁止模式：只显式设置保证/禁止两项，其余故事保持原状不覆盖
                            if (storyTarget.Contains(story.Id))
                            {
                                cgs.SetStorySetting(storyConfig, true);
                            }
                            else if (storyForbidden != null && storyForbidden.Contains(story.Id))
                            {
                                cgs.SetStorySetting(storyConfig, false);
                            }
                        }
                        else
                        {
                            // 精确模式：选中=保证，未选中=禁止
                            cgs.SetStorySetting(storyConfig, storyTarget.Contains(story.Id));
                        }
                    }
                }
                Screen.RefreshRowsAndDescriptions();
            }
            finally
            {
                suppressRefreshCancel = false;
            }
        }

        /// <summary>
        /// 界面刷新（用户手动改种子/切星群等）时调用：正在搜索则取消，同时同步按钮可用状态。
        /// </summary>
        public void OnScreenRefreshed()
        {
            if (IsRolling && !suppressRefreshCancel)
            {
                StopRoll();
            }
            UpdateButtonState();
        }

        public void UpdateButtonState()
        {
            if (RollButton == null)
            {
                return;
            }
            var cgs = CustomGameSettings.Instance;
            ClusterLayout layout = cgs != null ? cgs.GetCurrentClusterLayout() : null;
            bool fixedCoord = layout != null && layout.fixedCoordinate != -1;
            if (fixedCoord && IsRolling)
            {
                StopRoll();
            }
            RollButton.isInteractable = !fixedCoord || IsRolling;
            var tip = RollButton.GetComponent<ToolTip>();
            if (tip != null)
            {
                tip.SetSimpleTooltip(fixedCoord
                    ? "固定坐标星群无法筛选种子"
                    : (IsRolling ? "点击停止筛选" : "按设置的特质条件自动筛选种子（点击可停止）"));
            }
        }

        public void SetRollButtonText(string text)
        {
            if (RollButton == null)
            {
                return;
            }
            LocText label = RollButton.GetComponentInChildren<LocText>(true);
            if (label != null)
            {
                label.SetText(text);
            }
            UpdateButtonState();
        }
    }
}
