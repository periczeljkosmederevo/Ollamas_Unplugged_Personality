using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ollamas_Unplugged_Personality.Utilities
{
    public class FileSystemToolService
    {
        private readonly string _workspaceRoot;
        private readonly Func<string, string, bool> _confirmWriteAction;

        // Folderi koje agent treba da ignoriše prilikom listanja projekta
        private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".vs", "bin", "obj", "node_modules", ".idea"
        };

        /// <param name="workspaceRoot">Dozvoljeni radni folder na disku.</param>
        /// <param name="confirmWriteAction">Opcioni delegat (npr. MessageBox na MainForm) koji pita korisnika pre izmene/brisanja fajla.</param>
        public FileSystemToolService(string workspaceRoot, Func<string, string, bool> confirmWriteAction = null)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
                throw new DirectoryNotFoundException("Radni direktorijum nije validan ili ne postoji.");

            _workspaceRoot = Path.GetFullPath(workspaceRoot);
            _confirmWriteAction = confirmWriteAction;
        }

        /// <summary>
        /// Izvršava zahtevani alat koji je model pozvao preko JSON-a.
        /// </summary>
        public string ExecuteTool(string functionName, JsonElement arguments)
        {
            try
            {
                return functionName switch
                {
                    "list_directory" => ListDirectory(GetStringArg(arguments, "relative_path", "")),
                    "read_file" => ReadFile(GetStringArg(arguments, "relative_path", "")),
                    "write_file" => WriteFile(
                        GetStringArg(arguments, "relative_path", ""),
                        GetStringArg(arguments, "content", "")),
                    "create_directory" => CreateDirectory(GetStringArg(arguments, "relative_path", "")),
                    "delete_file" => DeleteFile(GetStringArg(arguments, "relative_path", "")),
                    _ => $"Greška: Nepoznat alat '{functionName}'."
                };
            }
            catch (Exception ex)
            {
                return $"Greška pri izvršavanju alata '{functionName}': {ex.Message}";
            }
        }

        private string ResolveSafePath(string relativePath)
        {
            relativePath = (relativePath ?? string.Empty).Trim().TrimStart('/', '\\');
            string combinedPath = Path.GetFullPath(Path.Combine(_workspaceRoot, relativePath));

            if (!combinedPath.StartsWith(_workspaceRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Pristup zabranjen: Putanja izlazi van dozvoljenog radnog foldera.");
            }

            return combinedPath;
        }

        public string ListDirectory(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!Directory.Exists(fullPath))
                return $"Greška: Direktorijum '{relativePath}' ne postoji.";

            var sb = new StringBuilder();
            sb.AppendLine($"Sadržaj foldera '{(string.IsNullOrEmpty(relativePath) ? "/" : relativePath)}':");

            foreach (var dir in Directory.GetDirectories(fullPath))
            {
                string dirName = Path.GetFileName(dir);
                if (!IgnoredFolders.Contains(dirName))
                {
                    sb.AppendLine($"[DIR]  {dirName}/");
                }
            }

            foreach (var file in Directory.GetFiles(fullPath))
            {
                var info = new FileInfo(file);
                sb.AppendLine($"[FILE] {info.Name} ({info.Length} bytes)");
            }

            return sb.ToString();
        }

        public string ReadFile(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!File.Exists(fullPath))
                return $"Greška: Fajl '{relativePath}' ne postoji.";

            var info = new FileInfo(fullPath);
            if (info.Length > 150_000) // Zaštita od prepunjavanja konteksta (150 KB)
                return $"Greška: Fajl '{relativePath}' je prevelik ({info.Length} bajtova) za direktno čitanje.";

            return File.ReadAllText(fullPath, Encoding.UTF8);
        }

        public string WriteFile(string relativePath, string content)
        {
            string fullPath = ResolveSafePath(relativePath);
            bool exists = File.Exists(fullPath);
            string actionDescription = exists ? $"Izmena postojećeg fajla: {relativePath}" : $"Kreiranje novog fajla: {relativePath}";

            if (_confirmWriteAction != null && !_confirmWriteAction(actionDescription, content))
            {
                return "Korisnik je odbio upis/izmenu ovog fajla.";
            }

            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(fullPath, content ?? string.Empty, new UTF8Encoding(false));
            return $"Uspešno sačuvan fajl: {relativePath}";
        }

        public string CreateDirectory(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            Directory.CreateDirectory(fullPath);
            return $"Uspešno kreiran direktorijum: {relativePath}";
        }

        public string DeleteFile(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!File.Exists(fullPath))
                return $"Greška: Fajl '{relativePath}' ne postoji.";

            if (_confirmWriteAction != null && !_confirmWriteAction($"BRISANJE fajla: {relativePath}", ""))
            {
                return "Korisnik je odbio brisanje fajla.";
            }

            File.Delete(fullPath);
            return $"Uspešno obrisan fajl: {relativePath}";
        }

        private static string GetStringArg(JsonElement element, string propertyName, string defaultValue)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(propertyName, out JsonElement prop) &&
                prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString() ?? defaultValue;
            }
            return defaultValue;
        }
    }
}
