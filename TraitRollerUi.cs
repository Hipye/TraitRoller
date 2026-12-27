using System;
using System.Collections.Generic;
using HarmonyLib;
using Klei.CustomSettings;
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
        private static RectTransform settingsContentRt;

        public static void Attach(ColonyDestinationSelectScreen screen)
        {
            if (screen == null)
            {
                Debug.LogWarning("[TraitRoller] colony select screen not found; injection skipped");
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
                Debug.LogWarning("[TraitRoller] button template not found; injection skipped");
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
            Debug.Log("[TraitRoller] UI buttons injected");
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
            public List<GameObject> ModeGos = new List<GameObject>();
            public List<KeyValuePair<string, GameObject>> StoryGos = new List<KeyValuePair<string, GameObject>>();
            public List<KeyValuePair<string, GameObject>> ForbiddenGos = new List<KeyValuePair<string, GameObject>>();
        }

        private sealed class StoryCheckRefs
        {
            public GameObject Guaranteed;
            public GameObject Forbidden;
        }

        private sealed class WorldUi
        {
            public string WorldPath;
            public GameObject EnabledGo;
            public GameObject ForceGo;
            public GameObject NoneGo;
            public List<GameObject> MatchModeGos = new List<GameObject>();
            public List<GameObject> MinCountGos = new List<GameObject>();
            public List<GameObject> MaxCountGos = new List<GameObject>();
            public GameObject CountPanelGo;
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
                Debug.LogWarning("[TraitRoller] cluster not found; cannot open settings");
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
                MaxSize = new Vector2(1200f, 0f)
            };
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Spacing = 4;
            dialog.Body.Alignment = TextAnchor.UpperLeft;

            string clusterName = Localize(layout.name, layout.name);
            dialog.Body.AddChild(new PLabel("ClusterHeader")
            {
                Text = "当前星群：" + clusterName,
                TextAlignment = TextAnchor.MiddleLeft
            });
            dialog.Body.AddChild(new PLabel("ClusterHint")
            {
                Text = "启用=参与筛选；强制=锁定所选特质（仅首个同类星球生效）；匹配模式=精确/子集/数量",
                TextAlignment = TextAnchor.MiddleLeft
            });

            var content = new PPanel("Content")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 6,
                Alignment = TextAnchor.UpperLeft,
                Margin = new RectOffset(0, 0, 0, 4),
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };

            // 种子收藏 + 完整坐标方案
            content.AddChild(BuildSeedFavoritesSection(screen, config));
            content.AddChild(BuildCoordinateSchemesSection(screen, cgs, config));

            var worldsUi = new List<WorldUi>();
            // 世界区双列布局：按各区块高度贪心分到较矮的一列，把 9 个星球区块高度减半以便整屏直显
            var worldColumns = new PPanel[2];
            var worldColumnHeights = new float[2];
            for (int c = 0; c < 2; c++)
            {
                worldColumns[c] = new PPanel("WorldCol" + c)
                {
                    Direction = PanelDirection.Vertical,
                    Spacing = 4,
                    Alignment = TextAnchor.UpperLeft,
                    FlexSize = new Vector2(1f, 0f),
                    DynamicSize = true
                };
            }
            for (int w = 0; w < worldPaths.Count; w++)
            {
                string worldPath = worldPaths[w];
                WorldRuleConfig rule = config.EnsureRule(worldPath);
                ProcGen.World world = SettingsCache.worlds.GetWorldData(worldPath);
                string worldName = world != null ? Localize(world.name, worldPath) : worldPath;

                int traitRows;
                IUIComponent worldSection = BuildWorldSection(worldPath, worldName, world, rule, worldsUi, out traitRows);
                int col = worldColumnHeights[0] <= worldColumnHeights[1] ? 0 : 1;
                worldColumns[col].AddChild(worldSection);
                worldColumnHeights[col] += WorldSectionHeightEstimate(traitRows) + 4f;
            }
            var worldsRow = new PPanel("WorldsRow")
            {
                Direction = PanelDirection.Horizontal,
                Spacing = 8,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };
            worldsRow.AddChild(worldColumns[0]);
            worldsRow.AddChild(worldColumns[1]);
            content.AddChild(worldsRow);

            // 故事特质区
            var storyUi = new StoryUi();
            content.AddChild(BuildStorySection(config, storyUi));

            // 不用滚动：内容直接放进 Body，对话框高度按内容自适应（MaxSize 高度 0 = 不设上限）
            content.AddOnRealize(go => settingsContentRt = go.transform as RectTransform);
            dialog.Body.AddChild(content);

            dialog.AddButton("save", "保存并应用", null, null, null);
            dialog.AddButton("defaults", "恢复默认", null, null, null);
            dialog.AddButton("close", "关闭", null, null, null);

            dialog.DialogClosed = key =>
            {
                dialogOpen = false;
                settingsContentRt = null;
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
            ForceRefreshLayout();
            DumpScrollLayout("open-after-show");
        }

        /// <summary>
        /// 动态增删子元素或切换数量模式后，重建内容与对话框布局，并把对话框高度重设到
        /// 内容首选高度（无滚动，保证全部内容始终可见）。
        /// </summary>
        private static void ForceRefreshLayout()
        {
            if (settingsContentRt != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(settingsContentRt);
            }
            if (currentDialog != null)
            {
                RectTransform dialogRt = currentDialog.transform as RectTransform;
                if (dialogRt != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(dialogRt);
                    float prefH = LayoutUtility.GetPreferredHeight(dialogRt);
                    if (prefH > 0f)
                    {
                        dialogRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(680f, prefH));
                        LayoutRebuilder.ForceRebuildLayoutImmediate(dialogRt);
                    }
                }
            }
        }

        /// <summary>
        /// 诊断用：打印对话框/Body/内容 的尺寸。仅调试期保留。
        /// </summary>
        private static void DumpScrollLayout(string tag)
        {
            try
            {
                float dialogH = -1f, dialogW = -1f, bodyH = -1f, bodyW = -1f, contentH = -1f, contentW = -1f;
                if (currentDialog != null)
                {
                    RectTransform dialogRt = currentDialog.transform as RectTransform;
                    if (dialogRt != null)
                    {
                        dialogH = dialogRt.rect.height;
                        dialogW = dialogRt.rect.width;
                        Transform bodyTr = currentDialog.transform.Find("Body");
                        if (bodyTr != null)
                        {
                            RectTransform bodyRt = bodyTr as RectTransform;
                            if (bodyRt != null)
                            {
                                bodyH = bodyRt.rect.height;
                                bodyW = bodyRt.rect.width;
                            }
                        }
                    }
                }
                if (settingsContentRt != null)
                {
                    contentH = settingsContentRt.rect.height;
                    contentW = settingsContentRt.rect.width;
                }
                Debug.Log("[TraitRoller] [layout] " + tag
                    + " | dialogW=" + dialogW.ToString("F1")
                    + " dialogH=" + dialogH.ToString("F1")
                    + " bodyW=" + bodyW.ToString("F1")
                    + " bodyH=" + bodyH.ToString("F1")
                    + " contentW=" + contentW.ToString("F1")
                    + " contentH=" + contentH.ToString("F1")
                    + " screenH=" + Screen.height.ToString("F0"));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TraitRoller] DumpScrollLayout failed: " + e.Message);
            }
        }

        /// <summary>
        /// 估算单个世界区块的高度（标题行 24 + 匹配模式行 24 + 两处间距 4×2 + 特质行 22×行数，
        /// 无特质时一行提示标签约 20.7），仅用于双列分配时平衡两列高度。
        /// </summary>
        private static float WorldSectionHeightEstimate(int traitRows)
        {
            return 56f + (traitRows > 0 ? 22f * traitRows : 20.7f);
        }

        private static IUIComponent BuildWorldSection(string worldPath, string worldName, ProcGen.World world, WorldRuleConfig rule, List<WorldUi> worldsUi, out int traitRowCount)
        {
            traitRowCount = 0;
            var ui = new WorldUi { WorldPath = worldPath };
            worldsUi.Add(ui);

            var section = new PPanel("World_" + worldPath)
            {
                Direction = PanelDirection.Vertical,
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };

            // 标题行：与匹配模式行、特质网格共用 4×220 列方案，复选框列边界纵向对齐
            var header = new PGridPanel("Header_" + worldPath);
            header.DynamicSize = true;
            header.AddColumn(new GridColumnSpec(120f, 1f));
            header.AddColumn(new GridColumnSpec(120f, 1f));
            header.AddColumn(new GridColumnSpec(120f, 1f));
            header.AddColumn(new GridColumnSpec(120f, 1f));
            header.AddRow(new GridRowSpec(24f, 0f));

            header.AddChild(new PLabel("Name_" + worldPath)
            {
                Text = worldName,
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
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
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            header.AddChild(MakeCheck("Force_" + worldPath, "强制", ruleForce, null, go => ui.ForceGo = go),
                new GridComponentSpec(0, 2)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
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
                Margin = new RectOffset(2, 2, 2, 2)
            });
            section.AddChild(header);

            // 匹配模式：精确 / 子集 / 数量范围
            int initialMode = rule != null ? Mathf.Clamp(rule.MatchMode, 0, 2) : 0;
            var modeRow = new PGridPanel("MatchMode_" + worldPath);
            modeRow.DynamicSize = true;
            modeRow.AddColumn(new GridColumnSpec(120f, 1f));
            modeRow.AddColumn(new GridColumnSpec(120f, 1f));
            modeRow.AddColumn(new GridColumnSpec(120f, 1f));
            modeRow.AddColumn(new GridColumnSpec(120f, 1f));
            modeRow.AddRow(new GridRowSpec(24f, 0f));
            modeRow.AddChild(new PLabel("MatchModeLabel_" + worldPath)
            {
                Text = "匹配模式",
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
            });
            modeRow.AddChild(MakeRadio("MatchExact_" + worldPath, "精确", initialMode == 0, ui.MatchModeGos,
                (source, state) => SetCountPanelActive(ui, false), go => ui.MatchModeGos.Add(go)),
                new GridComponentSpec(0, 1)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            modeRow.AddChild(MakeRadio("MatchSubset_" + worldPath, "子集", initialMode == 1, ui.MatchModeGos,
                (source, state) => SetCountPanelActive(ui, false), go => ui.MatchModeGos.Add(go)),
                new GridComponentSpec(0, 2)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            modeRow.AddChild(MakeRadio("MatchCount_" + worldPath, "数量", initialMode == 2, ui.MatchModeGos,
                (source, state) => SetCountPanelActive(ui, true), go => ui.MatchModeGos.Add(go)),
                new GridComponentSpec(0, 3)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            section.AddChild(modeRow);

            // 数量范围（仅数量模式显示）
            var countPanel = new PPanel("CountRange_" + worldPath)
            {
                Direction = PanelDirection.Vertical,
                Spacing = 2,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };
            countPanel.AddOnRealize(go =>
            {
                ui.CountPanelGo = go;
                go.SetActive(initialMode == 2);
            });
            int initialMin = rule != null ? Mathf.Clamp(rule.MinCount, 0, 5) : 0;
            int initialMax = rule != null ? Mathf.Clamp(rule.MaxCount, 0, 5) : 5;
            if (initialMax < initialMin)
            {
                initialMax = initialMin;
            }
            countPanel.AddChild(BuildCountRow(worldPath, "Min", "最少数量", initialMin, ui.MinCountGos));
            countPanel.AddChild(BuildCountRow(worldPath, "Max", "最多数量", initialMax, ui.MaxCountGos));
            section.AddChild(countPanel);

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
                grid.DynamicSize = true;
                for (int c = 0; c < columns; c++)
                {
                    grid.AddColumn(new GridColumnSpec(120f, 1f));
                }
                int rows = (traitList.Count + columns - 1) / columns;
                traitRowCount = rows;
                for (int r = 0; r < rows; r++)
                {
                    grid.AddRow(new GridRowSpec(22f, 0f));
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
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };
            var header = new PGridPanel("StoryHeader");
            header.DynamicSize = true;
            header.AddColumn(new GridColumnSpec(320f, 1f));
            header.AddColumn(new GridColumnSpec(220f, 1f));
            header.AddColumn(new GridColumnSpec(220f, 1f));
            header.AddRow(new GridRowSpec(24f, 0f));
            header.AddChild(new PLabel("StoryTitle")
            {
                Text = "故事特质",
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
            });
            header.AddChild(MakeCheck("StoryEnabled", "启用故事特质筛选", config.StoryFilterEnabled, null, go => storyUi.EnabledGo = go),
                new GridComponentSpec(0, 1)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
            int initialStoryMode = config.StoryMode == 1 ? 1 : 0;
            var storyModeRow = new PPanel("StoryModeRow")
            {
                Direction = PanelDirection.Horizontal,
                Spacing = 6,
                Alignment = TextAnchor.MiddleLeft,
                DynamicSize = true
            };
            storyModeRow.AddChild(MakeRadio("StoryModeExact", "精确匹配", initialStoryMode == 0, storyUi.ModeGos, null,
                go => storyUi.ModeGos.Add(go)));
            storyModeRow.AddChild(MakeRadio("StoryModeForbid", "仅禁止", initialStoryMode == 1, storyUi.ModeGos, null,
                go => storyUi.ModeGos.Add(go)));
            header.AddChild(storyModeRow, new GridComponentSpec(0, 2)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
            });
            section.AddChild(header);

            var selected = new HashSet<string>(config.StoryTraits ?? new List<string>());
            var selectedForbidden = new HashSet<string>(config.StoryForbiddenTraits ?? new List<string>());
            var stories = new List<Database.Story>();
            if (Db.Get() != null && Db.Get().Stories != null)
            {
                // resources 已按 displayOrder 注册，保持原顺序
                stories.AddRange(Db.Get().Stories.resources);
            }

            var grid = new PGridPanel("StoryGrid");
            grid.DynamicSize = true;
            grid.AddColumn(new GridColumnSpec(320f, 1f));
            grid.AddColumn(new GridColumnSpec(220f, 1f));
            grid.AddColumn(new GridColumnSpec(220f, 1f));
            for (int r = 0; r < stories.Count; r++)
            {
                grid.AddRow(new GridRowSpec(22f, 0f));
            }
            for (int i = 0; i < stories.Count; i++)
            {
                Database.Story story = stories[i];
                string storyId = story.Id;
                string label = story.StoryTrait != null ? Localize(story.StoryTrait.name, storyId) : storyId;
                bool initialGuaranteed = selected.Contains(storyId);
                bool initialForbidden = !initialGuaranteed && selectedForbidden.Contains(storyId);
                var checks = new StoryCheckRefs();
                grid.AddChild(new PLabel("StoryName_" + storyId)
                {
                    Text = label,
                    TextAlignment = TextAnchor.MiddleLeft
                }, new GridComponentSpec(i, 0)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
                grid.AddChild(MakeCheck("StoryG_" + storyId, "保证", initialGuaranteed, (source, state) =>
                {
                    if (state == PCheckBox.STATE_CHECKED && checks.Forbidden != null)
                    {
                        PCheckBox.SetCheckState(checks.Forbidden, PCheckBox.STATE_UNCHECKED);
                    }
                }, go =>
                {
                    checks.Guaranteed = go;
                    storyUi.StoryGos.Add(new KeyValuePair<string, GameObject>(storyId, go));
                }), new GridComponentSpec(i, 1)
                {
                    Alignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(2, 2, 2, 2)
                });
                grid.AddChild(MakeCheck("StoryF_" + storyId, "禁止", initialForbidden, (source, state) =>
                {
                    if (state == PCheckBox.STATE_CHECKED && checks.Guaranteed != null)
                    {
                        PCheckBox.SetCheckState(checks.Guaranteed, PCheckBox.STATE_UNCHECKED);
                    }
                }, go =>
                {
                    checks.Forbidden = go;
                    storyUi.ForbiddenGos.Add(new KeyValuePair<string, GameObject>(storyId, go));
                }), new GridComponentSpec(i, 2)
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

        private static int CheckedIndex(List<GameObject> gos, int fallback)
        {
            for (int i = 0; i < gos.Count; i++)
            {
                if (IsChecked(gos[i]))
                {
                    return i;
                }
            }
            return fallback;
        }

        private static void SetCountPanelActive(WorldUi ui, bool active)
        {
            if (ui.CountPanelGo != null)
            {
                ui.CountPanelGo.SetActive(active);
            }
            ForceRefreshLayout();
            DumpScrollLayout("set-count-active=" + active);
        }

        private static IUIComponent BuildCountRow(string worldPath, string prefix, string labelText, int initial,
            List<GameObject> group)
        {
            var row = new PGridPanel(prefix + "Count_" + worldPath);
            row.DynamicSize = true;
            row.AddColumn(new GridColumnSpec(120f, 1f));
            row.AddColumn(new GridColumnSpec(120f, 1f));
            row.AddColumn(new GridColumnSpec(120f, 1f));
            row.AddColumn(new GridColumnSpec(120f, 1f));
            row.AddRow(new GridRowSpec(22f, 0f));
            row.AddChild(new PLabel(prefix + "Label_" + worldPath)
            {
                Text = labelText,
                TextAlignment = TextAnchor.MiddleLeft
            }, new GridComponentSpec(0, 0)
            {
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
            });
            var radios = new PPanel(prefix + "Radios_" + worldPath)
            {
                Direction = PanelDirection.Horizontal,
                Spacing = 6,
                Alignment = TextAnchor.MiddleLeft,
                DynamicSize = true
            };
            for (int v = 0; v <= 5; v++)
            {
                radios.AddChild(MakeRadio(prefix + "_" + worldPath + "_" + v, v.ToString(), initial == v, group, null,
                    go => group.Add(go)));
            }
            row.AddChild(radios, new GridComponentSpec(0, 1)
            {
                ColumnSpan = 3,
                Alignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(2, 2, 2, 2)
            });
            return row;
        }

        private static PCheckBox MakeRadio(string name, string text, bool initial, List<GameObject> group,
            PUIDelegates.OnChecked onChecked, PUIDelegates.OnRealize onRealize)
        {
            var cb = new PCheckBox(name)
            {
                Text = text,
                InitialState = initial ? PCheckBox.STATE_CHECKED : PCheckBox.STATE_UNCHECKED,
                ToolTip = ""
            };
            cb.OnChecked = (source, state) =>
            {
                // state 是点击前的旧状态；单选组内点击已选中项保持不变
                if (state == PCheckBox.STATE_CHECKED)
                {
                    PCheckBox.SetCheckState(source, PCheckBox.STATE_CHECKED);
                    return;
                }
                for (int i = 0; i < group.Count; i++)
                {
                    if (group[i] != null && group[i] != source)
                    {
                        PCheckBox.SetCheckState(group[i], PCheckBox.STATE_UNCHECKED);
                    }
                }
                PCheckBox.SetCheckState(source, PCheckBox.STATE_CHECKED);
                if (onChecked != null)
                {
                    onChecked(source, PCheckBox.STATE_CHECKED);
                }
            };
            if (onRealize != null)
            {
                cb.AddOnRealize(onRealize);
            }
            return cb;
        }

        private static int GetCurrentSeed(ColonyDestinationSelectScreen screen)
        {
            if (screen == null || screen.newGameSettingsPanel == null)
            {
                return 0;
            }
            string s = screen.newGameSettingsPanel.GetSetting(CustomGameSettingConfigs.WorldgenSeed);
            int seed;
            return int.TryParse(s, out seed) ? seed : 0;
        }

        private static string GetCurrentSeedText(ColonyDestinationSelectScreen screen)
        {
            int seed = GetCurrentSeed(screen);
            return seed > 0 ? seed.ToString() : "（未知）";
        }

        private static void UpdateLabelText(GameObject labelGo, string text)
        {
            if (labelGo == null)
            {
                return;
            }
            LocText loc = labelGo.GetComponentInChildren<LocText>(true);
            if (loc != null)
            {
                loc.SetText(text);
            }
        }

        private static void ApplySeed(ColonyDestinationSelectScreen screen, int seed)
        {
            if (screen == null || screen.newGameSettingsPanel == null)
            {
                return;
            }
            screen.newGameSettingsPanel.SetSetting(CustomGameSettingConfigs.WorldgenSeed, seed.ToString());
            screen.RefreshRowsAndDescriptions();
        }

        private static IUIComponent BuildSeedFavoritesSection(ColonyDestinationSelectScreen screen, TraitRollerConfig config)
        {
            var section = new PPanel("SeedFavSection")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };
            section.AddChild(new PLabel("SeedFavTitle")
            {
                Text = "种子收藏（点击收藏项应用该种子）",
                TextAlignment = TextAnchor.MiddleLeft
            });

            GameObject favContainer = null;
            GameObject currentLabelGo = null;

            var bar = new PPanel("SeedFavBar")
            {
                Direction = PanelDirection.Horizontal,
                Spacing = 8,
                Alignment = TextAnchor.MiddleLeft,
                DynamicSize = true
            };
            var currentLabel = new PLabel("SeedFavCurrent")
            {
                Text = "当前种子：" + GetCurrentSeedText(screen),
                TextAlignment = TextAnchor.MiddleLeft
            };
            currentLabel.OnRealize += go => currentLabelGo = go;
            bar.AddChild(currentLabel);
            bar.AddChild(new PButton("SeedFavAdd")
            {
                Text = "收藏当前种子",
                ToolTip = "把当前种子加入收藏",
                OnClick = source =>
                {
                    int seed = GetCurrentSeed(screen);
                    if (seed <= 0)
                    {
                        return;
                    }
                    if (config.SeedFavorites == null)
                    {
                        config.SeedFavorites = new List<int>();
                    }
                    if (!config.SeedFavorites.Contains(seed))
                    {
                        config.SeedFavorites.Add(seed);
                        TraitRollerConfigStore.Save();
                    }
                    if (favContainer != null)
                    {
                        RebuildFavorites(favContainer, config, screen, currentLabelGo);
                    }
                }
            });
            section.AddChild(bar);

            var list = new PPanel("SeedFavList")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                DynamicSize = true
            };
            list.AddOnRealize(go =>
            {
                favContainer = go;
                RebuildFavorites(go, config, screen, currentLabelGo);
            });
            section.AddChild(list);
            return section;
        }

        private static void RebuildFavorites(GameObject containerGo, TraitRollerConfig config,
            ColonyDestinationSelectScreen screen, GameObject currentLabelGo)
        {
            if (containerGo == null)
            {
                return;
            }
            ClearChildren(containerGo);
            var favorites = config.SeedFavorites ?? new List<int>();
            if (favorites.Count == 0)
            {
                var empty = new PLabel("SeedFavEmpty")
                {
                    Text = "（暂无收藏）",
                    TextAlignment = TextAnchor.MiddleLeft
                };
                GameObject emptyGo = empty.Build();
                emptyGo.transform.SetParent(containerGo.transform, false);
                PUIElements.SetAnchors(emptyGo, PUIAnchoring.Stretch, PUIAnchoring.Stretch);
                ForceRefreshLayout();
                DumpScrollLayout("rebuild-favorites-empty");
                return;
            }
            for (int i = 0; i < favorites.Count; i++)
            {
                int seed = favorites[i];
                var row = new PPanel("SeedFavRow_" + seed)
                {
                    Direction = PanelDirection.Horizontal,
                    Spacing = 6,
                    Alignment = TextAnchor.MiddleLeft,
                    DynamicSize = true
                };
                row.AddChild(new PButton("SeedFavApply_" + seed)
                {
                    Text = seed.ToString(),
                    ToolTip = "应用该种子",
                    OnClick = source =>
                    {
                        ApplySeed(screen, seed);
                        UpdateLabelText(currentLabelGo, "当前种子：" + GetCurrentSeedText(screen));
                    }
                });
                row.AddChild(new PButton("SeedFavDel_" + seed)
                {
                    Text = "删除",
                    ToolTip = "从收藏中移除",
                    OnClick = source =>
                    {
                        config.SeedFavorites.Remove(seed);
                        TraitRollerConfigStore.Save();
                        RebuildFavorites(containerGo, config, screen, currentLabelGo);
                    }
                });
                GameObject rowGo = row.Build();
                rowGo.transform.SetParent(containerGo.transform, false);
                PUIElements.SetAnchors(rowGo, PUIAnchoring.Stretch, PUIAnchoring.Stretch);
            }
            ForceRefreshLayout();
            DumpScrollLayout("rebuild-favorites-done");
        }

        private static void ClearChildren(GameObject containerGo)
        {
            for (int i = containerGo.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = containerGo.transform.GetChild(i);
                child.SetParent(null, false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        private static string GetCurrentCoordinate(CustomGameSettings cgs)
        {
            try
            {
                return cgs != null ? cgs.GetSettingsCoordinate() : "";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TraitRoller] failed to get current coordinate: " + e.Message);
                return "";
            }
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            return text.Length <= max ? text : text.Substring(0, max) + "...";
        }

        private static IUIComponent BuildCoordinateSchemesSection(ColonyDestinationSelectScreen screen,
            CustomGameSettings cgs, TraitRollerConfig config)
        {
            var section = new PPanel("CoordSchemeSection")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                FlexSize = new Vector2(1f, 0f),
                DynamicSize = true
            };
            section.AddChild(new PLabel("CoordSchemeTitle")
            {
                Text = "完整坐标方案（星群+种子+难度+故事+混合；点击应用/删除）",
                TextAlignment = TextAnchor.MiddleLeft
            });

            GameObject schemeContainer = null;
            GameObject currentCoordLabelGo = null;

            var bar = new PPanel("CoordSchemeBar")
            {
                Direction = PanelDirection.Horizontal,
                Spacing = 8,
                Alignment = TextAnchor.MiddleLeft,
                DynamicSize = true
            };
            var currentLabel = new PLabel("CoordSchemeCurrent")
            {
                Text = "当前坐标：" + Shorten(GetCurrentCoordinate(cgs), 64),
                TextAlignment = TextAnchor.MiddleLeft
            };
            currentLabel.OnRealize += go => currentCoordLabelGo = go;
            bar.AddChild(currentLabel);
            bar.AddChild(new PButton("CoordSchemeAdd")
            {
                Text = "保存当前坐标",
                ToolTip = "把当前完整设置坐标保存为方案",
                OnClick = source =>
                {
                    string coord = GetCurrentCoordinate(cgs);
                    if (string.IsNullOrEmpty(coord) || coord == "0-0-0-0-0")
                    {
                        return;
                    }
                    if (config.CoordinateSchemes == null)
                    {
                        config.CoordinateSchemes = new List<CoordinateScheme>();
                    }
                    config.CoordinateSchemes.Add(new CoordinateScheme
                    {
                        Name = "方案 " + (config.CoordinateSchemes.Count + 1),
                        Coordinate = coord
                    });
                    TraitRollerConfigStore.Save();
                    if (schemeContainer != null)
                    {
                        RebuildSchemes(schemeContainer, config, screen, cgs, currentCoordLabelGo);
                    }
                }
            });
            section.AddChild(bar);

            var list = new PPanel("CoordSchemeList")
            {
                Direction = PanelDirection.Vertical,
                Spacing = 4,
                Alignment = TextAnchor.UpperLeft,
                DynamicSize = true
            };
            list.AddOnRealize(go =>
            {
                schemeContainer = go;
                RebuildSchemes(go, config, screen, cgs, currentCoordLabelGo);
            });
            section.AddChild(list);
            return section;
        }

        private static void RebuildSchemes(GameObject containerGo, TraitRollerConfig config,
            ColonyDestinationSelectScreen screen, CustomGameSettings cgs, GameObject currentLabelGo)
        {
            if (containerGo == null)
            {
                return;
            }
            ClearChildren(containerGo);
            var schemes = config.CoordinateSchemes ?? new List<CoordinateScheme>();
            if (schemes.Count == 0)
            {
                var empty = new PLabel("CoordSchemeEmpty")
                {
                    Text = "（暂无方案）",
                    TextAlignment = TextAnchor.MiddleLeft
                };
                GameObject emptyGo = empty.Build();
                emptyGo.transform.SetParent(containerGo.transform, false);
                PUIElements.SetAnchors(emptyGo, PUIAnchoring.Stretch, PUIAnchoring.Stretch);
                ForceRefreshLayout();
                DumpScrollLayout("rebuild-schemes-empty");
                return;
            }
            for (int i = 0; i < schemes.Count; i++)
            {
                int index = i;
                CoordinateScheme scheme = schemes[i];
                var row = new PPanel("CoordSchemeRow_" + i)
                {
                    Direction = PanelDirection.Horizontal,
                    Spacing = 6,
                    Alignment = TextAnchor.MiddleLeft,
                    DynamicSize = true
                };
                row.AddChild(new PLabel("CoordSchemeName_" + i)
                {
                    Text = (scheme.Name ?? ("方案 " + (i + 1))) + "  " + Shorten(scheme.Coordinate, 48),
                    TextAlignment = TextAnchor.MiddleLeft
                });
                row.AddChild(new PButton("CoordSchemeApply_" + i)
                {
                    Text = "应用",
                    ToolTip = "应用该坐标方案（会覆盖星群、种子、难度、故事与混合设置）",
                    OnClick = source =>
                    {
                        ApplyCoordinate(screen, scheme.Coordinate);
                        UpdateLabelText(currentLabelGo, "当前坐标：" + Shorten(GetCurrentCoordinate(cgs), 64));
                    }
                });
                row.AddChild(new PButton("CoordSchemeDel_" + i)
                {
                    Text = "删除",
                    ToolTip = "删除该方案",
                    OnClick = source =>
                    {
                        if (config.CoordinateSchemes != null && index >= 0 && index < config.CoordinateSchemes.Count)
                        {
                            config.CoordinateSchemes.RemoveAt(index);
                            TraitRollerConfigStore.Save();
                            RebuildSchemes(containerGo, config, screen, cgs, currentLabelGo);
                        }
                    }
                });
                GameObject rowGo = row.Build();
                rowGo.transform.SetParent(containerGo.transform, false);
                PUIElements.SetAnchors(rowGo, PUIAnchoring.Stretch, PUIAnchoring.Stretch);
            }
            ForceRefreshLayout();
            DumpScrollLayout("rebuild-schemes-done");
        }

        private static void ApplyCoordinate(ColonyDestinationSelectScreen screen, string coordinate)
        {
            if (screen == null || screen.newGameSettingsPanel == null || string.IsNullOrEmpty(coordinate))
            {
                return;
            }
            try
            {
                string[] array = CustomGameSettings.ParseSettingCoordinate(coordinate);
                if (array.Length < 4 || array.Length > 6)
                {
                    return;
                }
                int seed;
                if (!int.TryParse(array[2], out seed))
                {
                    return;
                }
                ClusterLayout matched = null;
                foreach (string clusterName in SettingsCache.GetClusterNames())
                {
                    ClusterLayout data = SettingsCache.clusterLayouts.GetClusterData(clusterName);
                    if (data != null && data.coordinatePrefix == array[1])
                    {
                        matched = data;
                        break;
                    }
                }
                if (matched != null)
                {
                    screen.newGameSettingsPanel.SetSetting(CustomGameSettingConfigs.ClusterLayout, matched.filePath);
                }
                screen.newGameSettingsPanel.SetSetting(CustomGameSettingConfigs.WorldgenSeed, array[2]);
                screen.newGameSettingsPanel.ConsumeSettingsCode(array[3]);
                string storyCode = array.Length >= 5 ? array[4] : "0";
                screen.newGameSettingsPanel.ConsumeStoryTraitsCode(storyCode);
                string mixingCode = array.Length >= 6 ? array[5] : "0";
                screen.newGameSettingsPanel.ConsumeMixingSettingsCode(mixingCode);
                screen.RefreshRowsAndDescriptions();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TraitRoller] failed to apply coordinate scheme: " + e.Message);
            }
        }

        private static void CollectAndSave(TraitRollerConfig config, List<WorldUi> worldsUi, StoryUi storyUi)
        {
            for (int i = 0; i < worldsUi.Count; i++)
            {
                WorldUi ui = worldsUi[i];
                WorldRuleConfig rule = config.EnsureRule(ui.WorldPath);
                rule.Enabled = IsChecked(ui.EnabledGo);
                rule.Force = IsChecked(ui.ForceGo);
                rule.MatchMode = CheckedIndex(ui.MatchModeGos, 0);
                rule.MinCount = CheckedIndex(ui.MinCountGos, 0);
                rule.MaxCount = CheckedIndex(ui.MaxCountGos, 5);
                if (rule.MaxCount < rule.MinCount)
                {
                    rule.MaxCount = rule.MinCount;
                }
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
            config.StoryMode = CheckedIndex(storyUi.ModeGos, 0);
            var storyTraits = new List<string>();
            for (int i = 0; i < storyUi.StoryGos.Count; i++)
            {
                if (IsChecked(storyUi.StoryGos[i].Value))
                {
                    storyTraits.Add(storyUi.StoryGos[i].Key);
                }
            }
            var storyForbidden = new List<string>();
            for (int i = 0; i < storyUi.ForbiddenGos.Count; i++)
            {
                if (IsChecked(storyUi.ForbiddenGos[i].Value) && !storyTraits.Contains(storyUi.ForbiddenGos[i].Key))
                {
                    storyForbidden.Add(storyUi.ForbiddenGos[i].Key);
                }
            }
            config.StoryTraits = storyTraits;
            config.StoryForbiddenTraits = storyForbidden;
            TraitRollerRuntime.InvalidateCache();
            TraitRollerConfigStore.Save();
            Debug.Log("[TraitRoller] config saved: worldRules=" + config.WorldRules.Count + " storyTraits=" + storyTraits.Count + " storyForbidden=" + storyForbidden.Count + " storyFilter=" + config.StoryFilterEnabled);
        }
    }
}
