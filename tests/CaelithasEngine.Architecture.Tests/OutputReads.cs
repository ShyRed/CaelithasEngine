using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// Finds the Visual Output a Gameplay Output type reads (ADR 0029): every <c>[VisualOutput]</c> type or member that
/// its base types, fields, signatures, locals or method bodies name, its nested and compiler-made types included.
/// </summary>
/// <remarks>
/// It does not follow calls: a helper on an unmarked type that reads Visual Output internally is not seen, as with
/// <c>CE0003</c>. Mark such a helper, or the type it returns.
/// </remarks>
internal static class OutputReads
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly OpCode[] OneByte = new OpCode[256];
    private static readonly OpCode[] TwoByte = new OpCode[256];

#pragma warning disable CA1810 // The table needs a loop; a static constructor is the clearest place for it.
    static OutputReads()
#pragma warning restore CA1810
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var code = (OpCode)field.GetValue(null)!;
            (code.Size == 1 ? OneByte : TwoByte)[code.Value & 0xFF] = code;
        }
    }

    /// <summary>What <paramref name="gameplay"/> reads that is Visual Output, as readable lines; empty when nothing.</summary>
    public static IReadOnlyList<string> VisualReadsOf(Type gameplay)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        if (gameplay.IsDefined(typeof(VisualOutputAttribute), inherit: false))
        {
            found.Add($"{gameplay} is marked both [GameplayOutput] and [VisualOutput]");
        }

        foreach (var type in WithNested(gameplay))
        {
            Scan(type, found);
        }

        return [.. found];
    }

    private static IEnumerable<Type> WithNested(Type type)
    {
        yield return type;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            foreach (var inner in WithNested(nested))
            {
                yield return inner;
            }
        }
    }

    private static void Scan(Type type, SortedSet<string> found)
    {
        CheckType(type.BaseType, $"{type} derives from", found);
        foreach (var face in type.GetInterfaces())
        {
            CheckType(face, $"{type} implements", found);
        }

        foreach (var field in type.GetFields(Declared))
        {
            CheckType(field.FieldType, $"{type}.{field.Name} holds", found);
        }

        foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            var where = $"{type}.{method.Name}";
            if (method.IsDefined(typeof(VisualOutputAttribute), inherit: false) || IsVisualAccessor(method))
            {
                found.Add($"{where} is marked [VisualOutput] inside a [GameplayOutput] type");
            }

            if (method is MethodInfo info)
            {
                CheckType(info.ReturnType, $"{where} returns", found);
            }

            foreach (var parameter in method.GetParameters())
            {
                CheckType(parameter.ParameterType, $"{where} takes", found);
            }

            if (method.GetMethodBody() is { } body)
            {
                foreach (var local in body.LocalVariables)
                {
                    CheckType(local.LocalType, $"{where} keeps a local of", found);
                }

                ScanBody(method, body.GetILAsByteArray() ?? [], $"{where} uses", found);
            }
        }
    }

    // Walks the IL and checks every token an instruction names: calls, field access, new, casts, typeof and ldtoken.
    private static void ScanBody(MethodBase method, byte[] il, string where, SortedSet<string> found)
    {
        var typeArgs = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
        var methodArgs = method is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericArguments() : null;
        var at = 0;
        while (at < il.Length)
        {
            var code = il[at] == 0xFE ? TwoByte[il[at + 1]] : OneByte[il[at]];
            at += code.Size;
            switch (code.OperandType)
            {
                case OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok:
                    var member = method.Module.ResolveMember(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(at)), typeArgs, methodArgs);
                    if (member is Type named)
                    {
                        CheckType(named, where, found);
                    }
                    else if (member is not null)
                    {
                        CheckMember(member, where, found);
                    }

                    at += 4;
                    break;
                case OperandType.InlineSwitch:
                    at += 4 + (4 * BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(at)));
                    break;
                default:
                    at += OperandSize(code.OperandType);
                    break;
            }
        }
    }

    private static int OperandSize(OperandType operand) => operand switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        _ => 4,
    };

    // A member is Visual Output when it, its property, or a type it belongs to, returns, takes or holds is marked.
    private static void CheckMember(MemberInfo member, string where, SortedSet<string> found)
    {
        if (member.IsDefined(typeof(VisualOutputAttribute), inherit: false) || IsVisualAccessor(member))
        {
            found.Add($"{where} {member.DeclaringType}.{member.Name}, which is [VisualOutput]");
        }

        CheckType(member.DeclaringType, where, found);
        switch (member)
        {
            case FieldInfo field:
                CheckType(field.FieldType, where, found);
                break;
            case MethodBase method:
                if (method is MethodInfo info)
                {
                    CheckType(info.ReturnType, where, found);
                }

                foreach (var parameter in method.GetParameters())
                {
                    CheckType(parameter.ParameterType, where, found);
                }

                break;
        }
    }

    private static bool IsVisualAccessor(MemberInfo member) =>
        member is MethodInfo { IsSpecialName: true, DeclaringType: { } owner } accessor
        && owner.GetProperties(Declared).Any(property =>
            (property.GetMethod == accessor || property.SetMethod == accessor)
            && property.IsDefined(typeof(VisualOutputAttribute), inherit: false));

    private static void CheckType(Type? type, string where, SortedSet<string> found)
    {
        if (type is null || type.IsGenericParameter)
        {
            return;
        }

        if (type.HasElementType)
        {
            CheckType(type.GetElementType(), where, found);
            return;
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                CheckType(argument, where, found);
            }
        }

        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (current.IsDefined(typeof(VisualOutputAttribute), inherit: false))
            {
                found.Add($"{where} {type}, which is [VisualOutput]");
                return;
            }
        }
    }
}
