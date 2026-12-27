using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Services
{
    /// <summary>Reading an uploaded deposit slip and sending a stored one back.</summary>
    public static class SlipFiles
    {
        /// <summary>The largest slip and the rest of the form.</summary>
        public const int RequestLimit = EntrySlip.MaxBytes + 1024 * 1024;

        public static async Task<SlipUpload?> ReadSlipAsync(this IFormFile? file)
        {
            if (file is null) return null;
            if (file.Length > EntrySlip.MaxBytes) throw new StakeholderDomainException("The slip can be up to 10 MB.");
            using var memory = new MemoryStream();
            await file.CopyToAsync(memory);
            return new SlipUpload(file.FileName, memory.ToArray());
        }

        /// <summary>Shown in the browser. The type was decided from the content when it was stored, and the browser may not guess another.</summary>
        public static IActionResult SlipFile(this Controller controller, SlipFile? slip)
        {
            if (slip is null) return controller.NotFound();
            controller.Response.Headers.XContentTypeOptions = "nosniff";
            controller.Response.Headers.CacheControl = "no-store";
            controller.Response.Headers.ContentDisposition = $"inline; filename*=UTF-8\'\'{Uri.EscapeDataString(slip.FileName)}";
            return controller.File(slip.Content, slip.ContentType);
        }
    }
}
