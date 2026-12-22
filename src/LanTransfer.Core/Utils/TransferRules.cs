using System;
using System.IO;
using System.Linq;
using LanTransfer.Networking;
using LanTransfer.Protocol;

namespace LanTransfer.Utils
{
    /// <summary>
    /// Validation and file-naming rules shared by the WPF app and the CLI so both
    /// front ends accept, sanitize and resume exactly the same way.
    /// </summary>
    public static class TransferRules
    {
        public const int MaxDisplayNameLength = 32;

        /// <summary>Returns an error message, or null when the request is valid. Also yields the safe leaf filename.</summary>
        public static string? ValidateIncomingRequest(FileRequestPayload request, out string safeName)
        {
            safeName = string.Empty;
            if (request == null) return "Invalid request.";
            if (request.ProtocolVersion < TransferProtocol.Version)
                return "This device runs LAN Transfer Buddy 2.0 — update the sender to transfer to it.";
            if (request.Size < 0 || request.Size > ProtocolLimits.MaxFileSizeBytes) return "Invalid file size.";
            if (request.TransferPort <= 0 || request.TransferPort > 65535) return "Invalid transfer port.";
            if (request.SenderPort < 0 || request.SenderPort > 65535) return "Invalid sender port.";
            if (!string.IsNullOrEmpty(request.Checksum) && !ChecksumHelper.IsValidSha256(request.Checksum))
                return "Invalid checksum.";

            safeName = SanitizeFileName(request.Filename);
            if (safeName.Length == 0) return "Invalid filename.";
            return null;
        }

        /// <summary>Reduces an untrusted filename to a safe leaf name for the destination folder.</summary>
        public static string SanitizeFileName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            // Drop any directory components (both separators, even on non-Windows path styles).
            string name = raw.Replace('/', '\\');
            int slash = name.LastIndexOf('\\');
            if (slash >= 0) name = name.Substring(slash + 1);

            name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0 || name == "." || name == "..") return string.Empty;

            string ext = Path.GetExtension(name);
            string stem = Path.GetFileNameWithoutExtension(name);
            if (ext.Length > 24) ext = ext.Substring(0, 24);
            if (stem.Length == 0) stem = "file";

            if (IsReservedDeviceName(stem)) stem = "_" + stem;

            // Keep well below MAX_PATH for the final destination.
            int maxStem = Math.Max(1, 140 - ext.Length);
            if (stem.Length > maxStem) stem = stem.Substring(0, maxStem);

            return stem + ext;
        }

        public static bool IsReservedDeviceName(string stem)
        {
            string upper = stem.TrimEnd().ToUpperInvariant();
            if (upper is "CON" or "PRN" or "AUX" or "NUL") return true;
            if (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && upper[3] >= '1' && upper[3] <= '9')
                return true;
            return false;
        }

        public static string SanitizeDisplayName(string? name, string fallbackIp)
        {
            string cleaned = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (cleaned.Length == 0) cleaned = fallbackIp;
            if (cleaned.Length > 48) cleaned = cleaned.Substring(0, 48) + "…";
            return cleaned;
        }

        /// <summary>Clamps a locally chosen display name to the 32-character limit used by the UI.</summary>
        public static string NormalizeOwnDisplayName(string? raw)
        {
            string cleaned = new string((raw ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (cleaned.Length == 0) cleaned = "User";
            if (cleaned.Length > MaxDisplayNameLength) cleaned = cleaned.Substring(0, MaxDisplayNameLength);
            return cleaned;
        }

        /// <summary>Returns a non-existing path in <paramref name="directory"/>, adding " (n)" if needed.</summary>
        public static string GetUniqueDestinationPath(string directory, string fileName)
        {
            string candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate)) return candidate;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int i = 1; i < 100000; i++)
            {
                candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate)) return candidate;
            }
            return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
        }

        public static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }
    }
}
