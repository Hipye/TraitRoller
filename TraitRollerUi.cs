using System;
using System.Collections.Generic;
using HarmonyLib;
using PeterHan.PLib.UI;
using ProcGen;
using UnityEngine;
using UnityEngine.UI;

namespace TraitRoller
{
    /// <summary>
    /// 选图界面注入：克隆原版种子洗牌按钮，新增“筛选Roll”和“特质设置”按钮。
    /// </summary>
    [HarmonyPatch(typeof(ColonyDestinationSelectScreen), "OnSpawn")]
    public static class SelectScreenOnSpawnPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ColonyDestinationSelectScreen __instance)
        {
            try
            {
                TraitRollerUi.Attach(__instance);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }

    [HarmonyPatch(typeof(ColonyDestinationSelectScreen), nameof(ColonyDestinationSelectScreen.RefreshRowsAndDescriptions))]
    public static class SelectScreenRefreshPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ColonyDestinationSelectScreen __instance)
        {
            var runner = __instance.GetComponent<TraitRollerRunner>();
            if (runner != null)
            {
                runner.OnScreenRefreshed();
            }
        }
    }

    public static class TraitRollerUi
    {
        private static bool dialogOpen;
        private static GameObject currentDialog;

        public static void Attach(ColonyDestinationSelectScreen screen)
        {
            if (screen == null)
            {
                Debug.LogWarning("[TraitRoller] 未找到选图界面，无法注入界面");
                return;
            }
            // 优先克隆带文字的原版按钮作为模板，避免克隆纯图标按钮导致标签无法设置
            KButton template = screen.customizeButton;
            if (template == null)
            {
                template = screen.backButton;
            }
            if (template == null)
            {
                template = screen.launchButton;
            }
            if (template == null)
            {
                Debug.LogWarning("[TraitRoller] 未找到可用的按钮模板，无法注入界面");
                return;
            }

            Transform parent = template.transform.parent;
            if (parent == null)
            {
                parent = screen.transform;
            }
            if (parent.Find("TraitRollerRollButton") != null)
            {
                return;
            }
            int insertIndex = template.transform.GetSiblingIndex();

            GameObject rollGo = UnityEngine.Object.Instantiate(template.gameObject, parent);
            rollGo.name = "TraitRollerRollButton";
            rollGo.transform.SetSiblingIndex(insertIndex);

            GameObject settingsGo = UnityEngine.Object.Instantiate(template.gameObject, parent);
            settingsGo.name = "TraitRollerSettingsButton";
            settingsGo.transform.SetSiblingIndex(insertIndex + 1);

            // 克隆体不再沿用原版按钮事件
            KButton rollButton = rollGo.GetComponent<KButton>();
            KButton settingsButton = settingsGo.GetComponent<KButton>();
            if (rollButton != null)
            {
                rollButton.ClearOnClick();
            }
            if (settingsButton != null)
            {
                settingsButton.ClearOnClick();
            }

            SetLabel(rollGo, "筛选Roll");
            SetLabel(settingsGo, "特质设置");
            FitButtonWidth(rollGo, 150f);
            FitButtonWidth(settingsGo, 140f);

            // 若父节点不是自动布局组，手动把两个新按钮排到模板按钮左侧
            bool hasLayoutGroup = parent.GetComponent<HorizontalLayoutGroup>() != null
                || parent.GetComponent<VerticalLayoutGroup>() != null;
            if (!hasLayoutGroup)
            {
                RectTransform templateRt = template.GetComponent<RectTransform>();
                RectTransform rollRt = rollGo.GetComponent<RectTransform>();
                RectTransform settingsRt = settingsGo.GetComponent<RectTransform>();
                if (templateRt != null && rollRt != null && settingsRt != null)
                {
                    rollRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 150f);
                    settingsRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 140f);
                    Vector2 basePos = templateRt.anchoredPosition;
                    settingsRt.anchoredPosition = new Vector2(basePos.x - 140f - 8f, basePos.y);
                    rollRt.anchoredPosition = new Vector2(basePos.x - 140f - 150f - 16f, basePos.y);
                }
            }

            TraitRollerRunner runner = screen.gameObject.AddComponent<TraitRollerRunner>();
            runner.Screen = screen;
            runner.RollButton = rollButton;

            if (rollButton != null)
            {
                rollButton.onClick += runner.ToggleRoll;
            }
            if (settingsButton != null)
            {
                settingsButton.onClick += () => OpenSettingsDialog(screen);
            }
            runner.UpdateButtonState();
            Debug.Log("[TraitRoller] 界面按钮已注入");
        }

        private static void SetLabel(GameObject buttonGo, string text)
        {
            LocText label = buttonGo.GetComponentInChildren<LocText>(true);
            if (label != null)
            {
                label.SetText(text);
            }
            ToolTip tip = buttonGo.GetComponent<ToolTip>();
            if (tip != null)
            {
                tip.SetSimpleTooltip(text);
            }
        }

        private static void FitButtonWidth(GameObject buttonGo, float width)
        {
            var le = buttonGo.GetComponent<LayoutElement>();
            if (le == null)
            {
                le = buttonGo.AddComponent<LayoutElement>();
            }
            le.preferredWidth = width;
            le.minWidth = width;
            le.flexibleWidth = 0f;
        }

        private sealed class StoryUi
        {
            public GameObject EnabledGo;
            public List<KeyValuePair<string, GameObject>> StoryGos = new List<KeyValuePair<string, GameObject>>();
        }

        private sealed class WorldUi
        {
            public string WorldPath;
            public GameObject EnabledGo;
            public GameObject ForceGo;
            public GameObject NoneGo;
            public List<KeyValuePair<string, GameObject>> TraitGos = new List<KeyValuePair<string, GameObject>>();
        }

        public static void CloseDialogIfOpen()
        {
            dialogOpen = false;
            if (currentDialog != null)
            {
                UnityEngine.Object.Destroy(currentDialog);
                currentDialog = null;
            }
        }

        public static void OpenSettingsDialog(ColonyDestinationSelectScreen screen)
        {
            if (dialogOpen)
            {
                return;
            }
            var cgs = CustomGameSettings.Instance;
            ClusterLayout layout = cgs != null ? cgs.GetCurrentClusterLayout() : null;
            if (layout == null)
            {
                Debug.LogWarning("[TraitRoller] 无法获取当前星群，无法打开设置");
                return;
            }

            TraitRollerConfig config = TraitRollerConfigStore.Current;
            // 为当前星群出现但配置里还没有的星球补一条默认不启用的规则
            var worldPaths = new List<string>();
            for (int i = 0; i < layout.worldPlacements.Count; i++)
            {
                string wp = layout.worldPlacements[i].world;
                if (!worldPaths.Contains(wp))
                {
                    worldPaths.Add(wp);
                    config.EnsureRule(wp);
                }
            }

            GameObject parentGo = PDialog.GetParentObject();
            if (parentGo == null)
            {
                parentGo = screen.gameObject;
            }

            var dialog = new PDialog("TraitRollerSettings")
            {
                Title = "特质筛选设置",
                Parent = parentGo,
                Draggable = true,
                Size = new Vector2(1040f, 680f),
                MaxSize = new Vector2(1200f, 800f)
            };
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Spacing = 6;
            dialog.Body.Alignment = TextAnchor.UpperLeft;

            string clusterName = Localize(layout.name, layout.name);
            dialog.Body.AddChild(new PLabel("ClusterHeader")
            {
                Text = "当前星群：" + clusterName + "    启用=参与筛选；强制=锁定所选特质（仅首个同类星球生效；空=无特质）",
                TextAlignment = TextAnchor.MiddleLeft
            });

            var content = new PPanel("Content")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 12,
                Alignment = TextAnchor.UpperLeft,
                Margin = new RectOffset(0, 0, 0, 14)
            };

            var worldsUi = new List<WorldUi>();
            for (int w = 0; w < worldPaths.Count; w++)
            {
                string worldPath = worldPaths[w];
                WorldRuleConfig rule = config.EnsureRule(worldPath);
                ProcGen.World world = SettingsCache.worlds.GetWorldData(worldPath);
                string worldName = world != null ? Localize(world.name, worldPath) : worldPath;

                content.AddChild(BuildWorldSection(worldPath, worldName, world, rule, worldsUi));
            }

            // 故事特质区
            var storyUi = new StoryUi();
            content.AddChild(BuildStorySection(config, storyUi));

            var scroll = new PScrollPane("SettingsScroll")
            {
                Child = content,
                ScrollHorizontal = false,
                ScrollVertical = true,
                AlwaysShowVertical = true,
                FlexSize = new Vector2(1f, 1f)
            };
            dialog.Body.AddChild(scroll);

            dialog.AddButton("save", "保存并应用", null, null, null);
            dialog.AddButton("defaults", "恢复默认", null, null, null);
            dialog.AddButton("close", "关闭", null, null, null);

            dialog.DialogClosed = key =>
            {
                dialogOpen = false;
                if (currentDialog != null)
                {
                    UnityEngine.Object.Destroy(currentDialog);
                    currentDialog = null;
                }
                if (key == "save")
                {
                    CollectAndSave(config, worldsUi, storyUi);
                    if (screen != null)
                    {
                        screen.RefreshRowsAndDescriptions();
                    }
                }
                else if (key == "defaults")
                {
                    TraitRollerConfigStore.ResetToDefault();
                    TraitRollerConfigStore.Save();
                    TraitRollerRuntime.InvalidateCache();
                    if (screen != null)
                    {
                        screen.RefreshRowsAndDescriptions();
                    }
                    OpenSettingsDialog(screen);
                }
            };

            dialog.OnRealize += go => currentDialog = go;
            dialogOpen = true;
            dialog.Show();
        }

        private static IUIComponent BuildWorldSection(string worldPath, string worldName, ProcGen.World world, WorldRuleConfig rule, List<WorldUi> worldsUi)
        {
            var ui = new WorldUi { WorldPath = worldPath };
            worldsUi.Add(ui);

            var section = new PPanel("World_" + worldPath)
            {
                Direction = PanelDirection.Vertical,
                Spacing = 8,
                Alignment = TextAnchor.UpperLeft
            };

            // 标题行：固定列，星球名与下方特质网格首列同宽，保证复选框纵向对齐
            var header = new PGridPanel("Header_" + worldPath);
            header.AddColumn(new GridColumnSpec(220f, 0f));
            header.AddColumn(new GridColumnSpec(90f, 0f));
            header.AddColumn(new GridColumnSpec(90f, 0f));
            header.AddColumn(new GridColumnSpec(160f, 0f));
            header.AddRow(new GridRowSpec(30f, 0f));

            header.AddChild(new PLabel("Name_" + worldPath)
            {
                Text = worldName,
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(0, 0, 2, 2)
            });

            bool ruleEnabled = rule != null && rule.Enabled;
            bool ruleForce = rule != null && rule.Force;
            bool ruleEmpty = rule == null || rule.Traits == null || rule.Traits.Count == 0;

            var traitGos = new List<KeyValuePair<string, GameObject>>();
            ui.TraitGos = traitGos;

            header.AddChild(MakeCheck("Enabled_" + worldPath, "启用", ruleEnabled, null, go => ui.EnabledGo = go),
                new GridComponentSpec(0, 1)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(0, 0, 2, 2)
                });
            header.AddChild(MakeCheck("Force_" + worldPath, "强制", ruleForce, null, go => ui.ForceGo = go),
                new GridComponentSpec(0, 2)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(0, 0, 2, 2)
                });
            PCheckBox noneCb = MakeCheck("None_" + worldPath, "无特质", ruleEmpty, (source, state) =>
            {
                if (state == PCheckBox.STATE_CHECKED)
                {
                    for (int i = 0; i < traitGos.Count; i++)
                    {
                        PCheckBox.SetCheckState(traitGos[i].Value, PCheckBox.STATE_UNCHECKED);
                    }
                }
                else
                {
                    // 至少要保留一个选项：没有勾选任何特质时，取消“无特质”会自动勾回
                    bool any = false;
                    for (int i = 0; i < traitGos.Count; i++)
                    {
                        if (PCheckBox.GetCheckState(traitGos[i].Value) == PCheckBox.STATE_CHECKED)
                        {
                            any = true;
                            break;
                        }
                    }
                    if (!any)
                    {
                        PCheckBox.SetCheckState(source, PCheckBox.STATE_CHECKED);
                    }
                }
            }, go => ui.NoneGo = go);
            header.AddChild(noneCb, new GridComponentSpec(0, 3)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(0, 0, 2, 2)
            });
            section.AddChild(header);

            // 该星球可用特质：规则允许的 + 配置中已选的（便于取消）
            var traitList = new List<WorldTrait>();
            if (world != null)
            {
                List<WorldTrait> cached = SettingsCache.GetCachedWorldTraits();
                for (int i = 0; i < cached.Count; i++)
                {
                    WorldTrait trait = cached[i];
                    if (world.IsValidTrait(trait))
                    {
                        traitList.Add(trait);
                    }
                }
            }
            var selected = new HashSet<string>(TraitRollerRuntime.FilterExistingTraits(rule != null ? rule.Traits : null));
            foreach (string selectedTrait in selected)
            {
                bool exists = false;
                for (int i = 0; i < traitList.Count; i++)
                {
                    if (traitList[i].filePath == selectedTrait)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    WorldTrait t = SettingsCache.GetCachedWorldTrait(selectedTrait, false);
                    if (t != null)
                    {
                        traitList.Add(t);
                    }
                }
            }

            var displayNames = new Dictionary<string, string>();
            for (int i = 0; i < traitList.Count; i++)
            {
                displayNames[traitList[i].filePath] = Localize(traitList[i].name, traitList[i].filePath);
            }
            traitList.Sort((a, b) => string.CompareOrdinal(displayNames[a.filePath], displayNames[b.filePath]));

            if (traitList.Count == 0)
            {
                section.AddChild(new PLabel("NoTraits_" + worldPath)
                {
                    Text = "（该星球禁用随机特质，仅支持无特质）",
                    TextAlignment = TextAnchor.MiddleLeft
                });
            }
            else
            {
                const int columns = 4;
                var grid = new PGridPanel("Traits_" + worldPath);
                for (int c = 0; c < columns; c++)
                {
                    grid.AddColumn(new GridColumnSpec(220f, 0f));
                }
                int rows = (traitList.Count + columns - 1) / columns;
                for (int r = 0; r < rows; r++)
                {
                    grid.AddRow(new GridRowSpec(28f, 0f));
                }
                for (int i = 0; i < traitList.Count; i++)
                {
                    string traitPath = traitList[i].filePath;
                    bool initial = selected.Contains(traitPath);
                    string label = displayNames[traitPath];
                    PCheckBox cb = MakeCheck("Trait_" + worldPath + "_" + traitPath, label, initial, (source, state) =>
                    {
                        if (ui.NoneGo == null)
                        {
                            return;
                        }
                        if (state == PCheckBox.STATE_CHECKED)
                        {
                            PCheckBox.SetCheckState(ui.NoneGo, PCheckBox.STATE_UNCHECKED);
                        }
                        else
                        {
                            // 最后一个特质被取消后，自动回到“无特质”，避免出现空选状态
                            bool any = false;
                            for (int t = 0; t < traitGos.Count; t++)
                            {
                                if (PCheckBox.GetCheckState(traitGos[t].Value) == PCheckBox.STATE_CHECKED)
                                {
                                    any = true;
                                    break;
                                }
                            }
                            if (!any)
                            {
                                PCheckBox.SetCheckState(ui.NoneGo, PCheckBox.STATE_CHECKED);
                            }
                        }
                    }, go =>
                    {
                        traitGos.Add(new KeyValuePair<string, GameObject>(traitPath, go));
                    });
                    grid.AddChild(cb, new GridComponentSpec(i / columns, i % columns)
                    {
                        Alignment = TextAnchor.MiddleLeft,
                        Margin = new RectOffset(2, 2, 2, 2)
                    });
                }
                section.AddChild(grid);
            }

            return section;
        }

        private static IUIComponent BuildStorySection(TraitRollerConfig config, StoryUi storyUi)
        {
            var section = new PPanel("StorySection")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 8,
                Alignment = TextAnchor.UpperLeft
            };
            var header = new PGridPanel("StoryHeader");
            header.AddColumn(new GridColumnSpec(220f, 0f));
            header.AddColumn(new GridColumnSpec(260f, 0f));
            header.AddRow(new GridRowSpec(30f, 0f));
            header.AddChild(new PLabel("StoryTitle")
            {
                Text = "故事特质（精确匹配）",
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(0, 0, 2, 2)
            });
            header.AddChild(MakeCheck("StoryEnabled", "启用故事特质筛选", config.StoryFilterEnabled, null, go => storyUi.EnabledGo = go),
                new GridComponentSpec(0, 1)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(0, 0, 2, 2)
                });
            section.AddChild(header);

            var selected = new HashSet<string>(config.StoryTraits ?? new List<string>());
            var stories = new List<Database.Story>();
            if (Db.Get() != null && Db.Get().Stories != null)
            {
                // resources 已按 displayOrder 注册，保持原顺序
                stories.AddRange(Db.Get().Stories.resources);
            }

            const int columns = 4;
            var grid = new PGridPanel("StoryGrid");
            for (int c = 0; c < columns; c++)
            {
                grid.AddColumn(new GridColumnSpec(220f, 0f));
            }
            int rows = (stories.Count + columns - 1) / columns;
            for (int r = 0; r < rows; r++)
            {
                grid.AddRow(new GridRowSpec(28f, 0f));
            }
            for (int i = 0; i < stories.Count; i++)
            {
                Database.Story story = stories[i];
                string label = story.StoryTrait != null ? Localize(story.StoryTrait.name, story.Id) : story.Id;
                bool initial = selected.Contains(story.Id);
                PCheckBox cb = MakeCheck("Story_" + story.Id, label, initial, null, go =>
                {
                    storyUi.StoryGos.Add(new KeyValuePair<string, GameObject>(story.Id, go));
                });
                grid.AddChild(cb, new GridComponentSpec(i / columns, i % columns)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            }
            section.AddChild(grid);
            return section;
        }

        private static string Localize(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key))
            {
                return fallback;
            }
            StringEntry entry;
            if (Strings.TryGet(key, out entry))
            {
                return entry.ToString();
            }
            return fallback;
        }

        private static PCheckBox MakeCheck(string name, string text, bool initial, PUIDelegates.OnChecked onChecked, PUIDelegates.OnRealize onRealize)
        {
            var cb = new PCheckBox(name)
            {
                Text = text,
                InitialState = initial ? PCheckBox.STATE_CHECKED : PCheckBox.STATE_UNCHECKED,
                ToolTip = ""
            };
            // PCheckBox 点击时只回调当前状态，不会自动翻转；这里显式切换状态并把新状态交给业务回调
            cb.OnChecked = (source, state) =>
            {
                int newState = state == PCheckBox.STATE_CHECKED ? PCheckBox.STATE_UNCHECKED : PCheckBox.STATE_CHECKED;
                PCheckBox.SetCheckState(source, newState);
                if (onChecked != null)
                {
                    onChecked(source, newState);
                }
            };
            if (onRealize != null)
            {
                cb.AddOnRealize(onRealize);
            }
            return cb;
        }

        private static bool IsChecked(GameObject go)
        {
            return go != null && PCheckBox.GetCheckState(go) == PCheckBox.STATE_CHECKED;
        }

        private static void CollectAndSave(TraitRollerConfig config, List<WorldUi> worldsUi, StoryUi storyUi)
        {
            for (int i = 0; i < worldsUi.Count; i++)
            {
                WorldUi ui = worldsUi[i];
                WorldRuleConfig rule = config.EnsureRule(ui.WorldPath);
                rule.Enabled = IsChecked(ui.EnabledGo);
                rule.Force = IsChecked(ui.ForceGo);
                var traits = new List<string>();
                bool none = IsChecked(ui.NoneGo);
                if (!none)
                {
                    for (int t = 0; t < ui.TraitGos.Count; t++)
                    {
                        if (IsChecked(ui.TraitGos[t].Value))
                        {
                            traits.Add(ui.TraitGos[t].Key);
                        }
                    }
                }
                rule.Traits = traits;
            }
            config.StoryFilterEnabled = IsChecked(storyUi.EnabledGo);
            var storyTraits = new List<string>();
            for (int i = 0; i < storyUi.StoryGos.Count; i++)
            {
                if (IsChecked(storyUi.StoryGos[i].Value))
                {
                    storyTraits.Add(storyUi.StoryGos[i].Key);
                }
            }
            config.StoryTraits = storyTraits;
            TraitRollerRuntime.InvalidateCache();
            TraitRollerConfigStore.Save();
            Debug.Log("[TraitRoller] 配置已保存：世界规则 " + config.WorldRules.Count + " 条，故事特质 " + storyTraits.Count + " 个，故事筛选=" + config.StoryFilterEnabled);
        }
    }
}
