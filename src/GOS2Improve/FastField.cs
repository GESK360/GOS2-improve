using System;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace GOS2Improve
{
    /// <summary>
    /// Fast, C# 5-compatible private field accessor compiled once via DynamicMethod (zero boxing).
    /// </summary>
    internal sealed class FastField<TOwner, TField>
    {
        private readonly Func<TOwner, TField> _getter;
        private readonly Action<TOwner, TField> _setter;
        private readonly FieldInfo _field;

        public FastField(string fieldName)
        {
            _field = AccessTools.Field(typeof(TOwner), fieldName);
            if (_field == null)
            {
                throw new MissingFieldException(typeof(TOwner).FullName, fieldName);
            }

            try
            {
                DynamicMethod gm = new DynamicMethod(
                    "get_" + typeof(TOwner).Name + "_" + fieldName,
                    typeof(TField),
                    new[] { typeof(TOwner) },
                    typeof(TOwner),
                    true);
                ILGenerator gil = gm.GetILGenerator();
                gil.Emit(OpCodes.Ldarg_0);
                gil.Emit(OpCodes.Ldfld, _field);
                gil.Emit(OpCodes.Ret);
                _getter = (Func<TOwner, TField>)gm.CreateDelegate(typeof(Func<TOwner, TField>));

                DynamicMethod sm = new DynamicMethod(
                    "set_" + typeof(TOwner).Name + "_" + fieldName,
                    typeof(void),
                    new[] { typeof(TOwner), typeof(TField) },
                    typeof(TOwner),
                    true);
                ILGenerator sil = sm.GetILGenerator();
                sil.Emit(OpCodes.Ldarg_0);
                sil.Emit(OpCodes.Ldarg_1);
                sil.Emit(OpCodes.Stfld, _field);
                sil.Emit(OpCodes.Ret);
                _setter = (Action<TOwner, TField>)sm.CreateDelegate(typeof(Action<TOwner, TField>));
            }
            catch
            {
                // Fallback to FieldInfo if DynamicMethod is restricted
                _getter = null;
                _setter = null;
            }
        }

        public TField Get(TOwner instance)
        {
            if (_getter != null) return _getter(instance);
            return (TField)_field.GetValue(instance);
        }

        public void Set(TOwner instance, TField value)
        {
            if (_setter != null) _setter(instance, value);
            else _field.SetValue(instance, value);
        }
    }
}
