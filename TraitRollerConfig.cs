using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace TraitRoller
{
    /// <summary>完整设置坐标方案</summary>
    public sealed class CoordinateScheme
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("coordinate")]
        public string Coordinate { get; set; }
    }

    public sealed class WorldRuleConfig
    {
        [JsonProperty("worldPath")]
        public string WorldPath { get; set; }

        [JsonProperty("enabled")]
        public bool Enabled { get; set; }

        [JsonProperty("force")]
        public bool Force { get; set; }

        [JsonProperty("traits")]
        public List<string> Traits { get; set; } = new List<string>();

        /// <summary>0=精确，1=子集，2=数量范围</summary>
        [JsonProperty("matchMode")]
        public int MatchMode { get; set; } = 0;

        /// <summary>数量范围模式：最少特质数</summary>
        [JsonProperty("minCount")]
        public int MinCount { get; set; } = 0;

        /// <summary>数量范围模式：最多特质数</summary>
        [JsonProperty("maxCount")]
        public int MaxCount { get; set; } = 5;
    }

    public sealed class TraitRollerConfig
    {
        [JsonProperty("storyFilterEnabled")]
        public bool StoryFilterEnabled { get; set; } = true;

        [JsonProperty("storyTraits")]
        public List<string> StoryTraits { get; set; } = new List<string>();

        /// <summary>0=精确匹配，1=仅禁止</summary>
        [JsonProperty("storyMode")]
        public int StoryMode { get; set; } = 0;

        [JsonProperty("storyForbiddenTraits")]
        public List<string> StoryForbiddenTraits { get; set; } = new List<string>();

        [JsonProperty("seedFavorites")]
        public List<int> SeedFavorites { get; set; } = new List<int>();

        [JsonProperty("coordinateSchemes")]
        public List<CoordinateScheme> CoordinateSchemes { get; set; } = new List<CoordinateScheme>();

        [JsonProperty("worldRules")]
        public List<WorldRuleConfig> WorldRules { get; set; } = new List<WorldRuleConfig>();

        public WorldRuleConfig FindRule(string worldPath)
        {
            if (WorldRules == null || string.IsNullOrEmpty(worldPath))
            {
                return null;
            }
            for (int i = 0; i < WorldRules.Count; i++)
            {
                if (WorldRules[i].WorldPath == worldPath)
                {
                    return WorldRules[i];
                }
            }
            return null;
        }

        public WorldRuleConfig EnsureRule(string worldPath)
        {
            var rule = FindRule(worldPath);
            if (rule == null)
            {
                rule = new WorldRuleConfig { WorldPath = worldPath, Enabled = false, Force = false, Traits = new List<string>() };
                WorldRules.Add(rule);
            }
            return rule;
        }
    }

    public static class TraitRollerConfigStore
    {
        public static TraitRollerConfig Current { get; private set; } = CreateDefault();

        public static string ConfigPath
        {
            get
            {
                string dir = Path.GetDirectoryName(typeof(TraitRollerConfigStore).Assembly.Location);
                if (string.IsNullOrEmpty(dir))
                {
                    dir = Directory.GetCurrentDirectory();
                }
                return Path.Combine(dir, "config.json");
            }
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var loaded = JsonConvert.DeserializeObject<TraitRollerConfig>(File.ReadAllText(ConfigPath));
                    if (loaded != null)
                    {
                        loaded.WorldRules = loaded.WorldRules ?? new List<WorldRuleConfig>();
                        loaded.StoryTraits = loaded.StoryTraits ?? new List<string>();
                        loaded.StoryForbiddenTraits = loaded.StoryForbiddenTraits ?? new List<string>();
                        loaded.SeedFavorites = loaded.SeedFavorites ?? new List<int>();
                        loaded.CoordinateSchemes = loaded.CoordinateSchemes ?? new List<CoordinateScheme>();
                        for (int i = 0; i < loaded.WorldRules.Count; i++)
                        {
                            loaded.WorldRules[i].Traits = loaded.WorldRules[i].Traits ?? new List<string>();
                        }
                        Current = loaded;
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[TraitRoller] failed to read config.json; using defaults: " + e.Message);
            }
            Current = CreateDefault();
            Save();
        }

        public static void Save()
        {
            try
            {
                File.WriteAllText(ConfigPath, JsonConvert.SerializeObject(Current, Formatting.Indented));
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[TraitRoller] failed to save config.json: " + e.Message);
            }
        }

        public static void ResetToDefault()
        {
            Current = CreateDefault();
        }

        public static TraitRollerConfig CreateDefault()
        {
            var cfg = new TraitRollerConfig
            {
                StoryFilterEnabled = true,
                StoryTraits = new List<string>
                {
                    "MegaBrainTank",          // 梦境合成仪
                    "LonelyMinion",           // 神秘隐士
                    "HijackHeadquarters",   // 打印截能仪
                    "CreatureManipulator",    // 小动物衍变器
                    "MorbRoverMaker",         // 生机组构仪
                },
                WorldRules = new List<WorldRuleConfig>()
            };

            // 默认配置对应截图：砂土起始星群（SandstoneStartCluster）的 9 颗星球
            AddRule(cfg, "expansion1::worlds/TerraMoonlet", new string[0]);                              // 砂土小行星：无特质
            AddRule(cfg, "expansion1::worlds/IdealLandingSite", new[] { "traits/BouldersMedium" });      // 辐照森林：中型石块
            AddRule(cfg, "expansion1::worlds/WarpOilySwamp", new[] { "traits/Geodes" });                 // 油质沼泽：晶洞
            AddRule(cfg, "expansion1::worlds/TundraMoonlet", new[] { "expansion1::traits/LushCore", "expansion1::traits/RadioactiveCrust" }); // 苔原：繁茂核心 + 放射性地壳
            AddRule(cfg, "expansion1::worlds/MarshyMoonlet", new string[0]);                             // 湿地小行星：无特质
            AddRule(cfg, "expansion1::worlds/MooMoonlet", new string[0]);                                // 海牛小行星：无特质
            AddRule(cfg, "expansion1::worlds/WaterMoonlet", new string[0]);                              // 水域小行星：无特质
            AddRule(cfg, "expansion1::worlds/NiobiumMoonlet", new[] { "expansion1::traits/LushCore" });  // 超导小行星：繁茂核心
            AddRule(cfg, "expansion1::worlds/RegolithMoonlet", new string[0]);                           // 浮土小行星：无特质
            return cfg;
        }

        private static void AddRule(TraitRollerConfig cfg, string worldPath, string[] traits)
        {
            cfg.WorldRules.Add(new WorldRuleConfig
            {
                WorldPath = worldPath,
                Enabled = true,
                Force = true,
                Traits = new List<string>(traits)
            });
        }
    }
}
