using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace MpbkpuLib.Settings;

/// <summary>
/// Type names of settings.json and of the job exports. Only types of the library are created (an export may come from
/// anybody). The names written when the jobs were in the GUI assembly ("MpbkpuGUI.Models.BackupJob, mpbkpugui", before
/// 2026-11-30) are read as the types of <see cref="MpbkpuLib.Settings"/>.
/// </summary>
public class SettingsBinder : DefaultSerializationBinder
{
    private const string OldAssembly = "mpbkpugui";
    private static readonly string Assembly = typeof(Job).Assembly.GetName().Name!;

    public override Type BindToType(string? assemblyName, string typeName)
    {
        if (string.Equals(assemblyName, OldAssembly, StringComparison.OrdinalIgnoreCase)) {
            typeName = typeName
                .Replace("MpbkpuGUI.Models.", $"{typeof(Job).Namespace}.")
                .Replace("MpbkpuGUI.Abstracts.", $"{typeof(Job).Namespace}.");
            assemblyName = Assembly;
        }
        if (!string.Equals(assemblyName, Assembly, StringComparison.OrdinalIgnoreCase))
            throw new JsonSerializationException($"Type not allowed: {typeName}, {assemblyName}");
        return base.BindToType(assemblyName, typeName);
    }
}
