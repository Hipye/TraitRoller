using System.Reflection;
using HarmonyLib;
using PeterHan.PLib.Core;
using UnityEngine;

namespace TraitRoller
{
    public sealed class TraitRollerMod : KMod.UserMod2
    {
        public override void OnLoad(Harmony harmony)
        {
            base.OnLoad(harmony);
            PUtil.InitLibrary();
            TraitRollerConfigStore.Load();
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            var plibAsm = typeof(PUtil).Assembly.GetName();
            Debug.Log("[TraitRoller] mod loaded; PLib host = " + plibAsm.Name + " " + plibAsm.Version
                + "; config = " + TraitRollerConfigStore.ConfigPath
                + "; rules = " + TraitRollerConfigStore.Current.WorldRules.Count);
        }
    }
}
