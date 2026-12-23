using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using Footlong.VendOS.ChipR;
using Footlong.VendOS.ItemSpawner;
using UnityEngine;

namespace ChiprBlueprintIndicators
{
    internal sealed class GameMembers
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        internal const int ItemYield = 4;

        internal readonly MethodInfo MoveNext;
        internal readonly MethodInfo Closed;
        internal readonly FieldInfo State;
        internal readonly FieldInfo App;
        internal readonly FieldInfo Slot;
        internal readonly FieldInfo Chip;
        internal readonly FieldInfo ItemIndex;
        internal readonly FieldInfo Container;
        internal readonly FieldInfo CachedExperience;
        internal readonly FieldInfo LevelRewards;
        internal readonly FieldInfo CachedLevelItems;
        internal readonly FieldInfo CachedLevel;

        internal GameMembers()
        {
            RequireModule(typeof(ChipR), "0d631d98-573a-4c25-a24f-9a8832c1712f");
            RequireModule(typeof(ItemDef), "d4cbc391-e499-4373-8b89-9f5a2db79d08");
            RequireModule(typeof(ExternalReference), "a9696185-3831-46ab-b4dc-30252484dd99");
            RequireModule(typeof(VersionedJsonSaveComponent), "14c24409-3727-48f0-b658-8352b429dcf8");

            var factory = RequireMethod(typeof(ChipR), "LoadContents", typeof(System.Collections.IEnumerator));
            var iterator = factory.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType;
            if (iterator?.DeclaringType != typeof(ChipR))
                throw new InvalidOperationException("CHIPR iterator type differs from the supported build.");
            MoveNext = RequireMethod(iterator, "MoveNext", typeof(bool));
            if (factory.MetadataToken != 0x0600337C || MoveNext.MetadataToken != 0x06003384 ||
                MoveNext.GetMethodBody()?.GetILAsByteArray()?.Length != 1982)
                throw new InvalidOperationException("CHIPR iterator body differs from the supported build.");

            Closed = RequireMethod(typeof(ChipR), "Closed", typeof(void));
            State = RequireField(iterator, "CG__1__state", typeof(int));
            App = RequireField(iterator, "CG__4__this", typeof(ChipR));
            Slot = RequireField(iterator, "CG_index_5__6", typeof(int));
            Chip = RequireField(iterator, "CG_chip_5__7", typeof(CHIP));
            ItemIndex = RequireField(iterator, "CG_i_5__9", typeof(int));
            Container = RequireField(typeof(ChipR), "_mainParametersContainer", typeof(Transform));
            // Read the cached field directly. The SaveData getter can create a save component.
            CachedExperience = RequireField(typeof(ExperienceManager).BaseType, "_saveData", typeof(ExperienceManager.ExperienceSaveData));
            LevelRewards = RequireField(typeof(ItemSpawner), "_levelUpRewards", typeof(LevelUpRewardsSO));
            CachedLevelItems = RequireField(typeof(ItemSpawner), "_levelUpRewardsItems", typeof(List<ItemDef>));
            CachedLevel = RequireField(typeof(ItemSpawner), "_lastLevel", typeof(int));
        }

        private static void RequireModule(Type type, string mvid)
        {
            if (type.Module.ModuleVersionId != new Guid(mvid))
                throw new InvalidOperationException("Unsupported game assembly " + type.Assembly.GetName().Name + ".");
        }

        private static FieldInfo RequireField(Type type, string name, Type expectedType)
        {
            var field = type.GetField(name, Instance);
            if (field == null || field.FieldType != expectedType)
                throw new MissingFieldException(type.FullName, name);
            return field;
        }

        private static MethodInfo RequireMethod(Type type, string name, Type returnType)
        {
            var method = type.GetMethod(name, Instance, null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != returnType || method.DeclaringType != type)
                throw new MissingMethodException(type.FullName, name);
            return method;
        }
    }
}
