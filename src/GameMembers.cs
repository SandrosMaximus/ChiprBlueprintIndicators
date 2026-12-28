using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.ChipR;
using Footlong.VendOS.ItemSpawner;
using Mono.Cecil;
using Mono.Cecil.Cil;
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
            var factory = RequireMethod(typeof(ChipR), "LoadContents", typeof(System.Collections.IEnumerator));
            var iterator = factory.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType;
            if (iterator?.DeclaringType != typeof(ChipR))
                throw new InvalidOperationException("Could not identify the CHIPR row iterator.");
            MoveNext = RequireMethod(iterator, "MoveNext", typeof(bool));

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

            if (!HasVerifiedItemYield(factory))
                throw new InvalidOperationException("Could not verify the CHIPR item row and yield sequence.");
        }

        private bool HasVerifiedItemYield(MethodInfo factory)
        {
            // Read only the installed CHIPR assembly. Token values locate today's methods without pinning a build.
            using var module = ModuleDefinition.ReadModule(factory.Module.FullyQualifiedName);
            if (module.Mvid != factory.Module.ModuleVersionId ||
                !(module.LookupToken(factory.MetadataToken) is MethodDefinition factoryBody) || !factoryBody.HasBody ||
                !(module.LookupToken(MoveNext.MetadataToken) is MethodDefinition iteratorBody) || !iteratorBody.HasBody)
                return false;
            var creation = factoryBody.Body.Instructions;
            if (creation.Count < 2 || creation[0].OpCode != OpCodes.Ldc_I4_0 ||
                creation[1].OpCode != OpCodes.Newobj ||
                !(creation[1].Operand is MethodReference ctor) || ctor.DeclaringType.FullName != iteratorBody.DeclaringType.FullName)
                return false;

            var code = iteratorBody.Body.Instructions.ToList();
            var item = code.FindIndex(IsItemCaption);
            if (item < 3 || item + 3 >= code.Count ||
                item != code.FindLastIndex(IsItemCaption) ||
                !AccessesField(code[item - 3], Container, OpCodes.Ldfld) ||
                !AccessesField(code[item + 2], ItemIndex, OpCodes.Ldflda))
                return false;

            var setText = typeof(ChipRLabel).GetProperty(nameof(ChipRLabel.Text))?.GetSetMethod();
            if (setText == null)
                return false;
            var storedItems = RequireField(typeof(CHIP), nameof(CHIP.StoredItems), typeof(List<ItemDef>));
            var previousRow = code.FindLastIndex(item - 1, instruction => Calls(instruction, setText));
            var rootItem = code.FindIndex(previousRow + 1, item - previousRow - 1,
                instruction => AccessesField(instruction, storedItems, OpCodes.Ldfld));
            var write = code.FindIndex(item + 3, instruction => Calls(instruction, setText));
            if (rootItem <= 0 || !AccessesField(code[rootItem - 1], Chip, OpCodes.Ldfld) ||
                write < 0 || write + 4 >= code.Count ||
                code[write + 1].OpCode != OpCodes.Ldarg_0 || code[write + 2].OpCode != OpCodes.Ldnull ||
                !AccessesField(code[write + 3], RequireField(MoveNext.DeclaringType, "CG__2__current", typeof(object)), OpCodes.Stfld))
                return false;

            var leave = code[write + 4];
            if ((leave.OpCode != OpCodes.Leave && leave.OpCode != OpCodes.Leave_S) || !(leave.Operand is Instruction yield) ||
                yield.OpCode != OpCodes.Ldc_I4_4 || yield.Next == null ||
                (yield.Next.OpCode != OpCodes.Stloc && yield.Next.OpCode != OpCodes.Stloc_S) ||
                !(yield.Next.Operand is VariableDefinition stateLocal))
                return false;
            // Follow the shared straight-line yield epilogue to the state assignment.
            for (var instruction = yield.Next.Next; instruction != null; instruction = instruction.Next)
            {
                if (AccessesField(instruction, State, OpCodes.Stfld))
                {
                    var load = instruction.Previous;
                    return load.Previous?.OpCode == OpCodes.Ldarg_0 &&
                        (load.OpCode == OpCodes.Ldloc || load.OpCode == OpCodes.Ldloc_S) &&
                        ReferenceEquals(load.Operand, stateLocal);
                }
                if (instruction.OpCode.FlowControl != FlowControl.Next ||
                    (ReferenceEquals(instruction.Operand, stateLocal) &&
                     instruction.OpCode != OpCodes.Ldloc && instruction.OpCode != OpCodes.Ldloc_S))
                    return false;
            }
            return false;
        }

        private static bool IsItemCaption(Instruction instruction) =>
            instruction.OpCode == OpCodes.Ldstr && Equals(instruction.Operand, "ITEM [");

        private static bool AccessesField(Instruction instruction, FieldInfo field, OpCode opcode) =>
            instruction.OpCode == opcode && instruction.Operand is FieldReference reference &&
            reference.Name == field.Name && reference.DeclaringType.FullName == field.DeclaringType.FullName.Replace('+', '/');

        private static bool Calls(Instruction instruction, MethodInfo method) =>
            (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
            instruction.Operand is MethodReference reference &&
            reference.Name == method.Name && reference.DeclaringType.FullName == method.DeclaringType.FullName;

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
