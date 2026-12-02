using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class BuildReport
{
    public static string Create(Il2CppProgram program, string fileName)
    {
        int classes = 0, structs = 0, interfaces = 0, enums = 0;
        foreach (var type in program.Types)
        {
            if (type.IsInterface) interfaces++;
            else if (type.IsEnum) enums++;
            else if (type.IsValueType) structs++;
            else classes++;
        }

        int withCode = program.Methods.Count(m => m.Address != 0);
        var shared = program.Methods.Where(m => m.Address != 0).GroupBy(m => m.Address).Where(g => g.Count() > 1).ToList();
        int sharedMethods = shared.Sum(g => g.Count());

        var builder = new StringBuilder();
        builder.AppendLine($"# Build report: {fileName}");
        builder.AppendLine();
        builder.AppendLine("| Item | Value |");
        builder.AppendLine("|---|---|");
        builder.AppendLine($"| Binary size | {program.Image.Raw.Length:N0} bytes |");
        builder.AppendLine($"| Metadata version | {program.Meta.Version} |");
        builder.AppendLine($"| Assemblies | {program.Images.Length:N0} |");
        builder.AppendLine($"| Types | {program.Types.Length:N0} ({classes:N0} classes, {structs:N0} structs, {interfaces:N0} interfaces, {enums:N0} enums) |");
        builder.AppendLine($"| Methods | {program.Methods.Length:N0} ({withCode:N0} with code) |");
        builder.AppendLine($"| Generic method instances | {program.GenericMethods.Length:N0} |");
        builder.AppendLine($"| Fields | {program.Meta.Fields.Length:N0} |");
        builder.AppendLine($"| Properties | {program.Meta.Properties.Length:N0} |");
        builder.AppendLine($"| Events | {program.Meta.Events.Length:N0} |");
        builder.AppendLine($"| String literals | {program.Meta.StringLiterals.Length:N0} |");
        builder.AppendLine($"| Methods sharing a code address | {sharedMethods:N0} in {shared.Count:N0} groups |");
        builder.AppendLine($"| BeeByte-style names | {(program.LooksBeeByteObfuscated ? "yes" : "no")} |");
        builder.AppendLine();
        var warnings = program.Image.LoadWarnings.Concat(program.Meta.Warnings).ToList();
        if (warnings.Count > 0)
        {
            builder.AppendLine("## Load warnings");
            builder.AppendLine();
            foreach (var warning in warnings) builder.AppendLine($"- {warning}");
            builder.AppendLine();
        }
        builder.AppendLine("## Assemblies");
        builder.AppendLine();
        builder.AppendLine("| Assembly | Types | Methods |");
        builder.AppendLine("|---|---:|---:|");
        foreach (var image in program.Images.OrderByDescending(i => i.TypeCount))
        {
            int methods = 0;
            for (int typeIndex = image.FirstType; typeIndex < image.FirstType + image.TypeCount && typeIndex < program.Types.Length; typeIndex++)
                methods += program.Types[typeIndex].Def.MethodCount;
            builder.AppendLine($"| {image.Name} | {image.TypeCount:N0} | {methods:N0} |");
        }
        return builder.ToString();
    }
}
