using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Klei.CustomSettings;
using ProcGen;
using ProcGenGame;
using UnityEngine;

namespace TraitRoller
{
    /// <summary>
    /// 共用的运行时辅助：特质过滤、混合后星群布局计算、强制补丁。
    /// </summary>
    public static class TraitRollerRuntime
    {
        public static List<string> FilterExistingTraits(IEnumerable<string> traits)
        {
            var result = new List<string>();
            if (traits == null)
            {
                return result;
            }
            var existing = new HashSet<string>(SettingsCache.GetCachedWorldTraitNames());
            foreach (string trait in traits)
            {
                if (!string.IsNullOrEmpty(trait) && existing.Contains(trait) && !result.Contains(trait))
                {
                    result.Add(trait);
                }
            }
            return result;
        }

        public static bool HasActiveWorldMixing()
        {
            var cgs = CustomGameSettings.Instance;
            if (cgs == null)
            {
                return false;
            }
            var active = cgs.GetActiveWorldMixingSettings();
            return active != null && active.Count > 0;
        }

        /// <summary>
        /// 计算某一种子下的有效星球布局（应用世界混搭后的结果），与预览/实际生成逻辑一致。
        /// 调用方需自行负责在批量搜索时关闭日志。
        /// </summary>
        public static List<WorldPlacement> ComputePlacements(ClusterLayout layout, int seed, bool hasMixing)
        {
            if (layout == null)
            {
                return new List<WorldPlacement>();
            }
            if (!hasMixing)
            {
                return layout.worldPlacements;
            }
            try
            {
                MutatedClusterLayout mutated = WorldgenMixing.DoWorldMixing(layout, seed, true, true);
                if (mutated != null && mutated.layout != null && mutated.layout.worldPlacements != null)
                {
                    return mutated.layout.worldPlacements;
                }
            }
            catch (Exception)
            {
                // 混合失败时回退到未混合布局（与原版 ReInitialize 的回退一致）
            }
            return layout.worldPlacements;
        }

        public static string GetMixingSignature()
        {
            var cgs = CustomGameSettings.Instance;
            if (cgs == null)
            {
                return "";
            }
            var active = cgs.GetActiveWorldMixingSettings();
            if (active == null || active.Count == 0)
            {
                return "";
            }
            var sb = new StringBuilder();
            for (int i = 0; i < active.Count; i++)
            {
                var cfg = active[i];
                sb.Append(cfg.id);
                sb.Append('=');
                var level = cgs.GetCurrentMixingSettingLevel(cfg);
                sb.Append(level != null ? level.id : "");
                sb.Append(';');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 过滤掉不存在或对该星球非法的特质路径，并去重。
        /// </summary>
        public static List<string> FilterValidTraits(ProcGen.World world, IEnumerable<string> traits)
        {
            var result = new List<string>();
            if (world == null || traits == null || world.disableWorldTraits || world.worldTraitRules == null)
            {
                return result;
            }
            var existing = new HashSet<string>(SettingsCache.GetCachedWorldTraitNames());
            foreach (string trait in traits)
            {
                if (string.IsNullOrEmpty(trait) || result.Contains(trait) || !existing.Contains(trait))
                {
                    continue;
                }
                WorldTrait cached = SettingsCache.GetCachedWorldTrait(trait, false);
                if (cached != null && world.IsValidTrait(cached))
                {
                    result.Add(trait);
                }
            }
            return result;
        }

        // 强制补丁使用的“当前种子下混合后布局”缓存
        private static string cachedKey;
        private static List<WorldPlacement> cachedPlacements;

        public static List<WorldPlacement> GetCurrentEffectivePlacements(ClusterLayout layout, int seed)
        {
            string sig = GetMixingSignature();
            string key = (layout != null ? layout.filePath : "") + "|" + seed + "|" + sig;
            if (key == cachedKey && cachedPlacements != null)
            {
                return cachedPlacements;
            }

            List<WorldPlacement> result = null;
            bool prevLog = UnityEngine.Debug.unityLogger.logEnabled;
            if (!string.IsNullOrEmpty(sig))
            {
                UnityEngine.Debug.unityLogger.logEnabled = false;
                try
                {
                    MutatedClusterLayout mutated = WorldgenMixing.DoWorldMixing(layout, seed, true, true);
                    if (mutated != null && mutated.layout != null)
                    {
                        result = mutated.layout.worldPlacements;
                    }
                }
                catch (Exception)
                {
                    result = null;
                }
                finally
                {
                    UnityEngine.Debug.unityLogger.logEnabled = prevLog;
                }
            }
            if (result == null)
            {
                result = layout != null ? layout.worldPlacements : new List<WorldPlacement>();
            }
            cachedKey = key;
            cachedPlacements = result;
            return result;
        }

        public static void InvalidateCache()
        {
            cachedKey = null;
            cachedPlacements = null;
        }
    }

    /// <summary>
    /// 前缀拦截 SettingsCache.GetRandomTraits：对启用“强制”的规则，
    /// 在该类型星球的第一个实例上返回精确配置的特质集合（空集合即无特质）。
    /// </summary>
    [HarmonyPatch(typeof(SettingsCache), nameof(SettingsCache.GetRandomTraits))]
    public static class GetRandomTraitsPatch
    {
        /// <summary>
        /// 筛选搜索期间绕过补丁，避免把候选种子的 seed 参数误判为当前设置的种子。
        /// </summary>
        public static bool Bypass;

        [HarmonyPrefix]
        public static bool Prefix(int seed, ProcGen.World world, ref List<string> __result)
        {
            if (Bypass || world == null)
            {
                return true;
            }
            var config = TraitRollerConfigStore.Current;
            if (config == null)
            {
                return true;
            }
            var cgs = CustomGameSettings.Instance;
            if (cgs == null)
            {
                return true;
            }
            ClusterLayout layout = cgs.GetCurrentClusterLayout();
            if (layout == null)
            {
                return true;
            }
            int baseSeed;
            try
            {
                baseSeed = cgs.GetCurrentWorldgenSeed();
            }
            catch (Exception)
            {
                return true;
            }
            // 非正种子时原版不生成任何世界特质，这里也不强制，避免预览与实际不一致
            if (baseSeed <= 0)
            {
                return true;
            }
            long diff = (long)seed - baseSeed;
            if (diff < 0)
            {
                return true;
            }

            List<WorldPlacement> placements = TraitRollerRuntime.GetCurrentEffectivePlacements(layout, baseSeed);
            if (diff >= placements.Count)
            {
                return true;
            }
            int index = (int)diff;
            if (placements[index].world != world.filePath)
            {
                return true;
            }

            // 仅强制该世界类型的第一个实例
            int firstIndex = -1;
            for (int i = 0; i < placements.Count; i++)
            {
                if (placements[i].world == world.filePath)
                {
                    firstIndex = i;
                    break;
                }
            }
            if (firstIndex != index)
            {
                return true;
            }

            WorldRuleConfig rule = config.FindRule(world.filePath);
            if (rule == null || !rule.Enabled || !rule.Force)
            {
                return true;
            }

            __result = TraitRollerRuntime.FilterValidTraits(world, rule.Traits);
            return false;
        }
    }
}
