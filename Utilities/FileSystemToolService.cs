using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ollamas_Unplugged_Personality.Utilities
{
    /// <summary>
    /// Provides sandboxed file-system operations (<c>list_directory</c>, <c>read_file</c>,
    /// <c>write_file</c>, <c>replace_in_file</c>, <c>create_directory</c>, and <c>delete_file</c>)
    /// invoked by an AI model via JSON tool calls, enforcing root-directory path isolation and
    /// optional user confirmation.
    /// </summary>
    public class FileSystemToolService
    {
        /// <summary>
        /// Normalized absolute path of the root workspace directory that restricts all file operations.
        /// </summary>
        private readonly string _workspaceRoot;

        /// <summary>
        /// Optional confirmation callback (such as a UI <c>MessageBox</c>) invoked before creating,
        /// modifying, or deleting files on disk.
        /// </summary>
        private readonly Func<string, string, bool> _confirmWriteAction;

        /// <summary>
        /// Case-insensitive set of build, cache, and version-control directory names excluded
        /// during directory listings to avoid polluting the model's context window.
        /// </summary>
        private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".vs", "bin", "obj", "node_modules", ".idea"
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="FileSystemToolService"/> class
        /// scoped to the specified <paramref name="workspaceRoot"/> directory.
        /// </summary>
        /// <param name="workspaceRoot">The allowed root workspace directory path on disk.</param>
        /// <param name="confirmWriteAction">
        /// Optional delegate invoked to request explicit user approval before modifying or deleting files.
        /// </param>
        /// <exception cref="DirectoryNotFoundException">
        /// Thrown when <paramref name="workspaceRoot"/> is null, whitespace, or does not exist on disk.
        /// </exception>
        public FileSystemToolService(string workspaceRoot, Func<string, string, bool> confirmWriteAction = null)
        {
            // Ensure the target workspace directory is valid and exists before allowing any I/O.
            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
                throw new DirectoryNotFoundException("Radni direktorijum nije validan ili ne postoji.");

            _workspaceRoot = Path.GetFullPath(workspaceRoot);
            _confirmWriteAction = confirmWriteAction;
        }

        /// <summary>
        /// Dispatches a JSON tool call emitted by the language model to the corresponding
        /// sandboxed file-system operation.
        /// </summary>
        /// <param name="functionName">The name of the tool requested by the model.</param>
        /// <param name="arguments">A <see cref="JsonElement"/> containing the tool's named parameters.</param>
        /// <returns>
        /// A human-readable result string describing the operation outcome or any error encountered.
        /// </returns>
        public string ExecuteTool(string functionName, JsonElement arguments)
        {
            try
            {
                // Route the requested function name to its corresponding file-system handler.
                return functionName switch
                {
                    "list_directory" => ListDirectory(GetStringArg(arguments, "relative_path", "")),
                    "read_file" => ReadFile(GetStringArg(arguments, "relative_path", "")),
                    "write_file" => WriteFile(
                        GetStringArg(arguments, "relative_path", ""),
                        GetStringArg(arguments, "content", "")),
                    "replace_in_file" => ReplaceInFile(
                        GetStringArg(arguments, "relative_path", ""),
                        GetStringArg(arguments, "old_text", ""),
                        GetStringArg(arguments, "new_text", ""),
                        GetBoolArg(arguments, "replace_all", false)),
                    "create_directory" => CreateDirectory(GetStringArg(arguments, "relative_path", "")),
                    "delete_file" => DeleteFile(GetStringArg(arguments, "relative_path", "")),
                    _ => $"Greška: Nepoznat alat '{functionName}'."
                };
            }
            catch (Exception ex)
            {
                // Return caught exceptions as structured tool feedback so the model can recover gracefully.
                return $"Greška pri izvršavanju alata '{functionName}': {ex.Message}";
            }
        }

        /// <summary>
        /// Resolves a workspace-relative path to a canonical full path and verifies that it
        /// remains strictly inside <see cref="_workspaceRoot"/> (preventing path-traversal escapes).
        /// </summary>
        /// <param name="relativePath">The path relative to the workspace root.</param>
        /// <returns>The validated, canonical full path on disk.</returns>
        /// <exception cref="UnauthorizedAccessException">
        /// Thrown when the resolved path escapes the allowed workspace root directory.
        /// </exception>
        private string ResolveSafePath(string relativePath)
        {
            // Normalize leading slashes and combine with the canonical workspace root.
            relativePath = (relativePath ?? string.Empty).Trim().TrimStart('/', '\\');
            string combinedPath = Path.GetFullPath(Path.Combine(_workspaceRoot, relativePath));

            // Block any path-traversal attempt (e.g., "..\") that escapes the workspace root.
            if (!combinedPath.StartsWith(_workspaceRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Pristup zabranjen: Putanja izlazi van dozvoljenog radnog foldera.");
            }

            return combinedPath;
        }

        /// <summary>
        /// Lists visible subdirectories (excluding <see cref="IgnoredFolders"/>) and files
        /// along with their byte sizes inside the specified workspace directory.
        /// </summary>
        /// <param name="relativePath">Relative path of the directory to list (empty for workspace root).</param>
        /// <returns>A formatted listing of directories and files, or an error message if not found.</returns>
        public string ListDirectory(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!Directory.Exists(fullPath))
                return $"Greška: Direktorijum '{relativePath}' ne postoji.";

            var sb = new StringBuilder();
            sb.AppendLine($"Sadržaj foldera '{(string.IsNullOrEmpty(relativePath) ? "/" : relativePath)}':");

            // Enumerate subdirectories while skipping noisy build/VCS folders.
            foreach (var dir in Directory.GetDirectories(fullPath))
            {
                string dirName = Path.GetFileName(dir);
                if (!IgnoredFolders.Contains(dirName))
                {
                    sb.AppendLine($"[DIR]  {dirName}/");
                }
            }

            // Enumerate files in the target directory along with their byte sizes.
            foreach (var file in Directory.GetFiles(fullPath))
            {
                var info = new FileInfo(file);
                sb.AppendLine($"[FILE] {info.Name} ({info.Length} bytes)");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Reads and returns the full UTF-8 text content of a file within the workspace,
        /// enforcing a 150 KB size limit to protect the model's context window.
        /// </summary>
        /// <param name="relativePath">Relative path to the file to read.</param>
        /// <returns>The file's UTF-8 text content, or an error message if missing or too large.</returns>
        public string ReadFile(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!File.Exists(fullPath))
                return $"Greška: Fajl '{relativePath}' ne postoji.";

            // Guard against reading oversized files that would overflow the LLM context window.
            var info = new FileInfo(fullPath);
            if (info.Length > 150_000) // Zaštita od prepunjavanja konteksta (150 KB)
                return $"Greška: Fajl '{relativePath}' je prevelik ({info.Length} bajtova) za direktno čitanje.";

            return File.ReadAllText(fullPath, Encoding.UTF8);
        }

        /// <summary>
        /// Creates a new file or overwrites an existing file with UTF-8 content (without BOM),
        /// requesting user confirmation via <see cref="_confirmWriteAction"/> beforehand and
        /// creating any missing parent directories automatically.
        /// </summary>
        /// <param name="relativePath">Relative path of the destination file.</param>
        /// <param name="content">The text content to write into the file.</param>
        /// <returns>A status message indicating whether the file was saved or rejected by the user.</returns>
        public string WriteFile(string relativePath, string content)
        {
            string fullPath = ResolveSafePath(relativePath);
            bool exists = File.Exists(fullPath);
            string actionDescription = exists ? $"Izmena postojećeg fajla: {relativePath}" : $"Kreiranje novog fajla: {relativePath}";

            // Require explicit user approval before modifying or creating a file on disk.
            if (_confirmWriteAction != null && !_confirmWriteAction(actionDescription, content))
            {
                return "Korisnik je odbio upis/izmenu ovog fajla.";
            }

            // Ensure parent directories exist when writing to a nested relative path.
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Write the file using UTF-8 without a byte-order mark (BOM).
            File.WriteAllText(fullPath, content ?? string.Empty, new UTF8Encoding(false));
            return $"Uspešno sačuvan fajl: {relativePath}";
        }

        /// <summary>
        /// Performs a targeted search-and-replace edit inside an existing workspace file without
        /// rewriting the entire file, normalizing line endings to match the target file and
        /// requiring explicit user approval via <see cref="_confirmWriteAction"/>.
        /// </summary>
        /// <param name="relativePath">Relative path of the target file to modify.</param>
        /// <param name="oldText">The exact text block to locate in the file.</param>
        /// <param name="newText">The replacement text block.</param>
        /// <param name="replaceAll">
        /// When <see langword="true"/>, replaces all occurrences of <paramref name="oldText"/>;
        /// when <see langword="false"/>, requires a unique match to prevent unintended edits.
        /// </param>
        /// <returns>A status message describing the outcome or any validation error.</returns>
        public string ReplaceInFile(string relativePath, string oldText, string newText, bool replaceAll = false)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!File.Exists(fullPath))
                return $"Greška: Fajl '{relativePath}' ne postoji.";

            if (string.IsNullOrEmpty(oldText))
                return "Greška: Parametar 'old_text' ne sme biti prazan.";

            var info = new FileInfo(fullPath);
            if (info.Length > 500_000)
                return $"Greška: Fajl '{relativePath}' je prevelik ({info.Length} bajtova) za parcijalnu izmenu.";

            string fileContent = File.ReadAllText(fullPath, Encoding.UTF8);

            // Detect the file's dominant line ending so JSON "\n" blocks match Windows "\r\n" files cleanly.
            bool usesCrlf = fileContent.Contains("\r\n", StringComparison.Ordinal);
            string normalizedOld = NormalizeLineEndings(oldText, usesCrlf);
            string normalizedNew = NormalizeLineEndings(newText ?? string.Empty, usesCrlf);

            int matchCount = CountOccurrences(fileContent, normalizedOld);
            if (matchCount == 0)
            {
                return $"Greška: Traženi blok teksta ('old_text') nije pronađen u fajlu '{relativePath}'. " +
                       "Proveri tačnost razmaka, uvlačenja (indentation) i naziva promenljivih pomoću 'read_file'.";
            }

            if (matchCount > 1 && !replaceAll)
            {
                return $"Greška: Pronađeno je {matchCount} poklapanja za 'old_text' u fajlu '{relativePath}'. " +
                       "Dodaj više okolnih linija konteksta u 'old_text' da bi izmena bila jedinstvena, ili postavi 'replace_all' na true.";
            }

            string diffPreview = $"--- PRE ---\n{normalizedOld}\n\n+++ POSLE +++\n{normalizedNew}";
            string actionDescription = $"Parcijalna izmena fajla: {relativePath} ({(replaceAll ? $"{matchCount} zamena" : "1 zamena")})";

            // Require explicit user approval before modifying the file on disk.
            if (_confirmWriteAction != null && !_confirmWriteAction(actionDescription, diffPreview))
            {
                return "Korisnik je odbio parcijalnu izmenu ovog fajla.";
            }

            string updatedContent = replaceAll
                ? fileContent.Replace(normalizedOld, normalizedNew, StringComparison.Ordinal)
                : ReplaceFirstOccurrence(fileContent, normalizedOld, normalizedNew);

            File.WriteAllText(fullPath, updatedContent, new UTF8Encoding(false));
            return $"Uspešno izvršena parcijalna izmena ({(replaceAll ? matchCount : 1)}x) u fajlu: {relativePath}";
        }

        /// <summary>
        /// Creates a directory (including any intermediate subdirectories) at the specified
        /// workspace-relative path.
        /// </summary>
        /// <param name="relativePath">Relative path of the directory to create.</param>
        /// <returns>A confirmation message indicating the directory was created.</returns>
        public string CreateDirectory(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            Directory.CreateDirectory(fullPath);
            return $"Uspešno kreiran direktorijum: {relativePath}";
        }

        /// <summary>
        /// Deletes an existing file at the specified workspace-relative path after obtaining
        /// explicit user approval via <see cref="_confirmWriteAction"/>.
        /// </summary>
        /// <param name="relativePath">Relative path of the file to delete.</param>
        /// <returns>A status message indicating whether the file was deleted, missing, or rejected by the user.</returns>
        public string DeleteFile(string relativePath)
        {
            string fullPath = ResolveSafePath(relativePath);
            if (!File.Exists(fullPath))
                return $"Greška: Fajl '{relativePath}' ne postoji.";

            // Require explicit user confirmation before permanently deleting a file.
            if (_confirmWriteAction != null && !_confirmWriteAction($"BRISANJE fajla: {relativePath}", ""))
            {
                return "Korisnik je odbio brisanje fajla.";
            }

            File.Delete(fullPath);
            return $"Uspešno obrisan fajl: {relativePath}";
        }

        /// <summary>
        /// Normalizes line endings in <paramref name="text"/> to either CRLF (<c>\r\n</c>) or LF (<c>\n</c>).
        /// </summary>
        private static string NormalizeLineEndings(string text, bool useCrlf)
        {
            string lfOnly = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            return useCrlf ? lfOnly.Replace("\n", "\r\n", StringComparison.Ordinal) : lfOnly;
        }

        /// <summary>
        /// Counts non-overlapping ordinal occurrences of <paramref name="substring"/> inside <paramref name="source"/>.
        /// </summary>
        private static int CountOccurrences(string source, string substring)
        {
            int count = 0;
            int index = 0;
            while ((index = source.IndexOf(substring, index, StringComparison.Ordinal)) != -1)
            {
                count++;
                index += substring.Length;
            }
            return count;
        }

        /// <summary>
        /// Replaces only the first ordinal occurrence of <paramref name="oldValue"/> with <paramref name="newValue"/>.
        /// </summary>
        private static string ReplaceFirstOccurrence(string source, string oldValue, string newValue)
        {
            int index = source.IndexOf(oldValue, StringComparison.Ordinal);
            if (index < 0)
                return source;

            return string.Concat(
                source.AsSpan(0, index),
                newValue,
                source.AsSpan(index + oldValue.Length));
        }

        /// <summary>
        /// Safely extracts a string property from a JSON object <see cref="JsonElement"/>,
        /// returning <paramref name="defaultValue"/> if the property is missing or not a string.
        /// </summary>
        /// <param name="element">The JSON object containing tool arguments.</param>
        /// <param name="propertyName">The name of the JSON property to read.</param>
        /// <param name="defaultValue">Fallback value returned when the property is absent or invalid.</param>
        /// <returns>The extracted string value, or <paramref name="defaultValue"/>.</returns>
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

        /// <summary>
        /// Safely extracts a boolean property from a JSON object <see cref="JsonElement"/>,
        /// returning <paramref name="defaultValue"/> if the property is missing or not a boolean.
        /// </summary>
        /// <param name="element">The JSON object containing tool arguments.</param>
        /// <param name="propertyName">The name of the JSON property to read.</param>
        /// <param name="defaultValue">Fallback value returned when the property is absent or invalid.</param>
        /// <returns>The extracted boolean value, or <paramref name="defaultValue"/>.</returns>
        private static bool GetBoolArg(JsonElement element, string propertyName, bool defaultValue)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(propertyName, out JsonElement prop) &&
                (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
            {
                return prop.GetBoolean();
            }
            return defaultValue;
        }
    }
}
