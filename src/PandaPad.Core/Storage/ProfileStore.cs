using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PandaPad.Core.Model;

namespace PandaPad.Core.Storage
{
    /// <summary>A file that could not be loaded, kept aside so nothing is silently lost.</summary>
    public sealed class LoadProblem
    {
        public string Path { get; init; } = "";
        public string Message { get; init; } = "";
    }

    /// <summary>
    /// Stores Routes as one JSON file each under %APPDATA%\PandaPad\Routes. Writes are
    /// atomic (temp file + replace) so a crash never leaves a half-written route.
    /// </summary>
    public sealed class ProfileStore
    {
        public string Directory { get; }

        public ProfileStore(string directory)
        {
            Directory = directory;
            System.IO.Directory.CreateDirectory(directory);
        }

        public static string DefaultRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PandaPad");

        public string PathFor(Guid id) => Path.Combine(Directory, id.ToString("N") + ProfileSerializer.FileExtension);

        public IReadOnlyList<Profile> LoadAll(out IReadOnlyList<LoadProblem> problems)
        {
            var result = new List<Profile>();
            var issues = new List<LoadProblem>();
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*" + ProfileSerializer.FileExtension))
            {
                try
                {
                    var profile = ProfileSerializer.Deserialize(File.ReadAllText(file, Encoding.UTF8));
                    // The file name is the identity. If the content's id disagrees (e.g. a copied file), trust the file name.
                    var fileId = Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var g) ? g : profile.Id;
                    if (fileId != profile.Id)
                        profile = new Profile(fileId, profile.Name, profile.Bindings, profile.Lighting, profile.CreatedUtc, profile.ModifiedUtc);
                    if (result.Any(p => p.Id == profile.Id))
                        continue;
                    result.Add(profile);
                }
                catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
                {
                    issues.Add(new LoadProblem { Path = file, Message = ex.Message });
                }
            }
            problems = issues;
            return result.OrderBy(p => p.CreatedUtc).ToList();
        }

        public void Save(Profile profile) => AtomicWrite(PathFor(profile.Id), ProfileSerializer.Serialize(profile));

        public void Delete(Guid id)
        {
            string path = PathFor(id);
            if (!File.Exists(path))
                return;
            // Keep one backup of a deleted route next to the others (ignored on load).
            string backup = path + ".deleted";
            if (File.Exists(backup))
                File.Delete(backup);
            File.Move(path, backup);
        }

        public static void AtomicWrite(string path, string content)
        {
            string? dir = Path.GetDirectoryName(path);
            if (dir != null)
                System.IO.Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temp, path, null, ignoreMetadataErrors: true);
            else
                File.Move(temp, path);
        }

        /// <summary>Export to a user-chosen path (always the full current format).</summary>
        public static void Export(Profile profile, string path) => AtomicWrite(path, ProfileSerializer.Serialize(profile));

        /// <summary>Import a route file as a new route (new identity, so it never overwrites an existing one).</summary>
        public static Profile Import(string path)
        {
            var info = new FileInfo(path);
            if (info.Length > 512 * 1024)
                throw new FormatException("The file is too large to be a route.");
            var profile = ProfileSerializer.Deserialize(File.ReadAllText(path, Encoding.UTF8));
            return profile.CloneAs(profile.Name);
        }
    }
}
