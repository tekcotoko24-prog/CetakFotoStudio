using System.IO;
using System.Text.Json;
using CetakFotoStudio.Models;

namespace CetakFotoStudio.Services;

public static class TemplateService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string BuiltInTemplatesDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Templates");

    public static string UserTemplatesDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CetakFotoStudio", "Templates");

    public static List<PhotoTemplate> LoadAllTemplates()
    {
        var result = new List<PhotoTemplate>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // User extensions take priority (can override or add new templates like polaroid, instax, dll.)
        Directory.CreateDirectory(UserTemplatesDir);
        LoadFromFolder(UserTemplatesDir, isBuiltIn: false, result, seenIds);

        if (Directory.Exists(BuiltInTemplatesDir))
            LoadFromFolder(BuiltInTemplatesDir, isBuiltIn: true, result, seenIds);

        return result.OrderBy(t => t.Category).ThenBy(t => t.Name).ToList();
    }

    private static void LoadFromFolder(string folder, bool isBuiltIn, List<PhotoTemplate> list, HashSet<string> seenIds)
    {
        foreach (var file in Directory.GetFiles(folder, "*.template.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var json = File.ReadAllText(file);
                var tpl = JsonSerializer.Deserialize<PhotoTemplate>(json, JsonOpts);
                if (tpl == null) continue;
                tpl.SourceFilePath = file;
                tpl.IsBuiltIn = isBuiltIn;
                if (seenIds.Add(tpl.Id))
                    list.Add(tpl);
            }
            catch
            {
                // Skip invalid extension file
            }
        }
    }

    public static PhotoTemplate ImportTemplateFile(string jsonPath)
    {
        var json = File.ReadAllText(jsonPath);
        var tpl = JsonSerializer.Deserialize<PhotoTemplate>(json, JsonOpts)
                  ?? throw new InvalidDataException("Format file template tidak valid.");

        if (string.IsNullOrWhiteSpace(tpl.Id))
            tpl.Id = Guid.NewGuid().ToString("N")[..8];

        Directory.CreateDirectory(UserTemplatesDir);
        var safeFile = string.Join("_", (tpl.Name + "-" + tpl.Id).Split(Path.GetInvalidFileNameChars())) + ".template.json";
        var dest = Path.Combine(UserTemplatesDir, safeFile);
        File.WriteAllText(dest, JsonSerializer.Serialize(tpl, JsonOpts));
        tpl.SourceFilePath = dest;
        tpl.IsBuiltIn = false;
        return tpl;
    }

    public static string SaveUserTemplate(PhotoTemplate tpl)
    {
        Directory.CreateDirectory(UserTemplatesDir);
        if (string.IsNullOrWhiteSpace(tpl.Id))
            tpl.Id = Guid.NewGuid().ToString("N")[..8];

        var safeFile = string.Join("_", (tpl.Name + "-" + tpl.Id).Split(Path.GetInvalidFileNameChars())) + ".template.json";
        var dest = !string.IsNullOrWhiteSpace(tpl.SourceFilePath) && !tpl.IsBuiltIn
            ? tpl.SourceFilePath
            : Path.Combine(UserTemplatesDir, safeFile);

        File.WriteAllText(dest, JsonSerializer.Serialize(tpl, JsonOpts));
        tpl.SourceFilePath = dest;
        tpl.IsBuiltIn = false;
        return dest;
    }

    public static void ExportTemplate(PhotoTemplate tpl, string destPath)
    {
        File.WriteAllText(destPath, JsonSerializer.Serialize(tpl, JsonOpts));
    }

    public static void DeleteUserTemplate(PhotoTemplate tpl)
    {
        if (tpl.IsBuiltIn || string.IsNullOrWhiteSpace(tpl.SourceFilePath)) return;
        if (File.Exists(tpl.SourceFilePath))
            File.Delete(tpl.SourceFilePath);
    }
}
