using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// Snapshot of the package's public surface (<c>PublicApi.txt</c> next to this file), so every API
/// change is deliberate. After an intended change, regenerate it with
/// <c>TETRA3_UPDATE_PUBLIC_API=1 dotnet test</c> and review the diff.
/// </summary>
public sealed class PublicApiSurfaceTests
{
    private const string FileName = "PublicApi.txt";

    [Fact]
    public void PublicSurface_MatchesTheSnapshot()
    {
        string actual = Describe(typeof(SolverDatabase).Assembly);
        string source = SourcePath();
        if (Environment.GetEnvironmentVariable("TETRA3_UPDATE_PUBLIC_API") == "1")
        {
            File.WriteAllText(source, actual);
            return;
        }
        string expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, FileName)).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.True(expected == actual, $"The public API changed. Review it and regenerate {FileName} with TETRA3_UPDATE_PUBLIC_API=1.\n{Diff(expected, actual)}");
    }

    internal static string Describe(Assembly assembly)
    {
        var lines = new List<string>();
        foreach (Type t in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            lines.Add($"{Kind(t)} {Name(t)}{Bases(t)}");
            var members = new List<string>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (MemberInfo m in t.GetMembers(flags))
            {
                if (Describe(t, m) is string s) members.Add("  " + s);
            }
            members.Sort(StringComparer.Ordinal);
            lines.AddRange(members.Distinct());
        }
        return string.Join("\n", lines) + "\n";
    }

    private static string? Describe(Type owner, MemberInfo m)
    {
        switch (m)
        {
            case ConstructorInfo c:
                return $"ctor({Params(c.GetParameters())})";
            case MethodInfo mi when !mi.IsSpecialName || mi.Name.StartsWith("op_", StringComparison.Ordinal):
                if (owner.IsEnum) return null;
                if (mi.GetCustomAttribute<CompilerGeneratedAttribute>() is not null && mi.Name is "<Clone>$") return null;
                string gen = mi.IsGenericMethod ? "<" + string.Join(", ", mi.GetGenericArguments().Select(Name)) + ">" : "";
                return $"{(mi.IsStatic ? "static " : "")}{Name(mi.ReturnType)} {mi.Name}{gen}({Params(mi.GetParameters())})";
            case PropertyInfo p:
                string acc = (p.GetMethod?.IsPublic == true ? "get; " : "") + (p.SetMethod?.IsPublic == true ? (IsInit(p.SetMethod) ? "init; " : "set; ") : "");
                bool stat = (p.GetMethod ?? p.SetMethod)!.IsStatic;
                string idx = p.GetIndexParameters() is { Length: > 0 } ip ? $"[{Params(ip)}]" : "";
                return $"{(stat ? "static " : "")}{Name(p.PropertyType)} {p.Name}{idx} {{ {acc}}}";
            case FieldInfo f when owner.IsEnum:
                return f.IsLiteral ? $"{f.Name} = {Convert.ToInt64(f.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture)}" : null;
            case FieldInfo f:
                return $"{(f.IsLiteral ? "const " : f.IsStatic ? "static " : "")}{(f.IsInitOnly ? "readonly " : "")}{Name(f.FieldType)} {f.Name}";
            case EventInfo e:
                return $"event {Name(e.EventHandlerType!)} {e.Name}";
            case Type nested:
                return $"nested {Kind(nested)} {nested.Name}";
            default:
                return null;
        }
    }

    private static bool IsInit(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static string Kind(Type t) =>
        t.IsEnum ? "enum"
        : t.IsInterface ? "interface"
        : t.IsValueType ? (t.GetCustomAttributes().Any(a => a.GetType().Name == "IsReadOnlyAttribute") ? "readonly struct" : "struct")
        : t.IsAbstract && t.IsSealed ? "static class"
        : t.IsSealed ? "sealed class"
        : "class";

    private static string Bases(Type t)
    {
        var parts = new List<string>();
        if (t.BaseType is Type b && b != typeof(object) && b != typeof(ValueType) && b != typeof(Enum)) parts.Add(Name(b));
        parts.AddRange(t.GetInterfaces().Where(i => i.IsPublic || i.IsNestedPublic).Select(Name).OrderBy(n => n, StringComparer.Ordinal));
        return parts.Count == 0 ? "" : " : " + string.Join(", ", parts);
    }

    private static string Params(ParameterInfo[] ps) => string.Join(", ", ps.Select(p =>
    {
        string mod = p.IsOut ? "out " : p.ParameterType.IsByRef ? (p.IsIn ? "in " : "ref ") : "";
        Type pt = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
        string def = p.HasDefaultValue ? " = " + (p.DefaultValue is null ? "null" : Convert.ToString(p.DefaultValue, System.Globalization.CultureInfo.InvariantCulture)!.ToLowerInvariant()) : "";
        return $"{mod}{Name(pt)} {p.Name}{def}";
    }));

    private static string Name(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is Type u) return Name(u) + "?";
        if (t.IsArray) return Name(t.GetElementType()!) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        if (t.IsGenericParameter) return t.Name;
        string n = t.IsNested ? Name(t.DeclaringType!) + "." + t.Name : (t.Namespace == "Tetra3Sharp" || t.Namespace == "System" ? t.Name : t.FullName ?? t.Name);
        if (t.IsGenericType)
        {
            n = n[..n.IndexOf('`', StringComparison.Ordinal)] + "<" + string.Join(", ", t.GetGenericArguments().Select(Name)) + ">";
        }
        return n;
    }

    private static string Diff(string expected, string actual)
    {
        var e = new HashSet<string>(expected.Split('\n'));
        var a = new HashSet<string>(actual.Split('\n'));
        var sb = new StringBuilder();
        foreach (string l in e.Except(a)) sb.Append("- ").Append(l).Append('\n');
        foreach (string l in a.Except(e)) sb.Append("+ ").Append(l).Append('\n');
        return sb.ToString();
    }

    private static string SourcePath([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, FileName);
}
