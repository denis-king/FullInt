using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// One rule for null: every public member given a null FullInt throws ArgumentNullException
    /// (FullInt is a class; BigInteger, a struct, has no null). The exceptions are equality and
    /// order, which take null as the other reference types do (== / Equals / CompareTo / Compare:
    /// null is equal only to null and below every number).
    /// </summary>
    [TestClass]
    public class FullIntNullTests
    {
#if NET6_0_OR_GREATER   // the nullable annotations are read by NullabilityInfoContext; net48 runs the same surface
        private static readonly HashSet<string> NullAllowed = new HashSet<string>
        {
            "op_Equality", "op_Inequality", "Equals", "CompareTo", "Compare",
        };

        private static bool Sample(Type t, out object? value)
        {
            if (t.IsByRef) t = t.GetElementType()!;
            value = null;
            if (t == typeof(FullInt)) value = new FullInt(7);
            else if (t == typeof(int)) value = 3;
            else if (t == typeof(long)) value = 3L;
            else if (t == typeof(ulong)) value = 3UL;
            else if (t == typeof(uint)) value = 3U;
            else if (t == typeof(double)) value = 2.0;
            else if (t == typeof(bool)) value = false;
            else if (t == typeof(string)) value = "5";
            else if (t == typeof(byte[])) value = new byte[] { 1 };
            else if (t == typeof(RoundingMode)) value = RoundingMode.HalfEven;
            else if (t == typeof(NumberStyles)) value = NumberStyles.Integer;
            else if (t == typeof(WordOrder)) value = WordOrder.MostSignificantFirst;
            else if (t == typeof(IFormatProvider)) value = CultureInfo.InvariantCulture;
            else if (t.IsValueType && !t.IsByRefLike && t.GetConstructor(Type.EmptyTypes) != null) value = Activator.CreateInstance(t);
            else if (t.IsValueType && !t.IsByRefLike && t.IsPrimitive) value = Activator.CreateInstance(t);
            else return false;
            return true;
        }

        [TestMethod]
        public void EveryMember_NullFullInt_ArgumentNullException()
        {
            var flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            var wrong = new List<string>();
            int calls = 0;
            foreach (var m in typeof(FullInt).GetMethods(flags))
            {
                if (NullAllowed.Contains(m.Name) || m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                var args = new object?[ps.Length];
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++) ok = Sample(ps[i].ParameterType, out args[i]);
                if (!ok) continue;
                for (int i = 0; i < ps.Length; i++)
                {
                    var t = ps[i].ParameterType;
                    if ((t.IsByRef ? t.GetElementType() : t) != typeof(FullInt) || ps[i].IsOut) continue;
                    // a parameter declared FullInt? takes null on purpose (DivRem(null, a, w): no quotient)
                    if (new NullabilityInfoContext().Create(ps[i]).WriteState == NullabilityState.Nullable) continue;
                    var call = (object?[])args.Clone();
                    for (int j = 0; j < call.Length; j++)
                        if (call[j] is FullInt f) call[j] = new FullInt(f);   // fresh objects: in-place forms write them
                    call[i] = null;
                    calls++;
                    string what = $"{m.Name}({string.Join(", ", Array.ConvertAll(ps, p => p.ParameterType.Name))}) #{i}";
                    try
                    {
                        m.Invoke(m.IsStatic ? null : new FullInt(7), call);
                        wrong.Add(what + ": no exception");
                    }
                    catch (TargetInvocationException e) when (e.InnerException is ArgumentNullException) { }
                    catch (TargetInvocationException e) { wrong.Add(what + ": " + e.InnerException!.GetType().Name); }
                }
            }
            Assert.IsTrue(calls > 100, $"calls {calls}");
            Assert.AreEqual(0, wrong.Count, $"{wrong.Count} of {calls}: " + string.Join("; ", wrong));
        }
#endif

        [TestMethod]
        public void EqualityAndOrder_TakeNull()
        {
            FullInt? n = null;
            var five = new FullInt(5);
            Assert.IsTrue(n == null && five != n && !(n == five));
            Assert.IsFalse(five.Equals(n));
            Assert.AreEqual(1, five.CompareTo(n));
            Assert.AreEqual(1, five.CompareTo((object?)null));
            Assert.AreEqual(1, FullInt.Compare(five, n!));
            Assert.AreEqual(-1, FullInt.Compare(n!, five));
            Assert.AreEqual(0, FullInt.Compare(n!, n!));
        }
    }
}
