using Microsoft.EntityFrameworkCore;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Infrastructure.Persistence;

namespace UavPms.AIInspectionService.Infrastructure.Services;

internal static class DirectAiCategoryMapping
{
    // Canonical defect codes from seed_local_dev.sql. Explicit AiLabel settings still win.
    private static readonly Dictionary<string, string> Canonical = new(StringComparer.Ordinal)
    {
        ["bird_nest"] = "BIRD_NEST",
        ["insulator_broken"] = "BROKEN_INSULATOR",
        ["broken_strand"] = "BROKEN_STRAND",
        ["insulator_flashover"] = "FLASHOVER",
        ["foreign_object"] = "FOREIGN_OBJECT"
    };

    public static async Task<bool> MapAsync(ApplicationDbContext db, List<DetectionDto> detections, CancellationToken ct)
    {
        var prefix = ProcessAiAnalysisResultCommandHandler.ModelLabelSettingPrefix;
        var settings = await db.SystemSettings.AsNoTracking().Where(s => !s.IsDeleted && s.Key.ToLower().StartsWith("ailabel:"))
            .Select(s => new { s.Key, s.Value }).ToListAsync(ct);
        var overrides = settings.ToLookup(s => s.Key[prefix.Length..], s => s.Value, StringComparer.OrdinalIgnoreCase);
        var categories = (await db.DefectCategories.AsNoTracking().Select(c => c.CategoryCode).ToListAsync(ct)).ToHashSet();
        foreach (var detection in detections)
        {
            var raw = detection.CategoryCode;
            if (overrides.Contains(raw))
            {
                var code = overrides[raw].FirstOrDefault()?.Trim();
                if (string.IsNullOrEmpty(code) || code.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!categories.Contains(code))
                    return false;
                continue; // Preserve the raw label for the callback handler to apply the configured mapping.
            }
            if (!Canonical.TryGetValue(raw, out var expected) || !categories.Contains(expected))
                return false;
            detection.CategoryCode = expected;
        }
        return true;
    }
}