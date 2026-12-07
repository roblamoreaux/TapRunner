using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using TapRunner.App.Models;

namespace TapRunner.App.Services
{
    /// <summary>Loads/saves the TapRunner JSON configuration file.</summary>
    public class ConfigService
    {
        static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public string ConfigFilePath { get; }

        public ConfigService()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TapRunner");
            ConfigFilePath = Path.Combine(dir, "config.json");
            ShareWithAllUsers(dir);
        }

        /// <summary>
        /// Lets every Windows user on the machine change the files in the shared %ProgramData%\TapRunner
        /// folder (config.json and the default logs). By default ProgramData only lets the user who
        /// created a file change it, so anyone else signed in couldn't save settings or write the logs.
        /// Best-effort: only the folder's owner (whoever ran TapRunner first) or an admin may change its
        /// permissions, so for anyone else this quietly does nothing.
        /// </summary>
        static void ShareWithAllUsers(string dir)
        {
            try
            {
                var folder = Directory.CreateDirectory(dir);
                var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
                const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                var security = folder.GetAccessControl();
                foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (rule.IdentityReference == users && rule.AccessControlType == AccessControlType.Allow
                        && (rule.FileSystemRights & FileSystemRights.Modify) == FileSystemRights.Modify
                        && rule.InheritanceFlags == inherit)
                        return;
                }
                // Inheritable, so Windows also applies it to the files already in the folder.
                security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, inherit,
                    PropagationFlags.None, AccessControlType.Allow));
                folder.SetAccessControl(security);
            }
            catch (Exception)
            {
                // Not the owner/admin, or the folder can't be reached - settings still load as before.
            }
        }

        public AppConfig Load()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    var json = File.ReadAllText(ConfigFilePath);
                    var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                    if (config != null)
                        return config;
                }
            }
            catch (Exception)
            {
                // Corrupt/unreadable config - fall back to defaults rather than crashing startup.
            }

            return new AppConfig();
        }

        public void Save(AppConfig config)
        {
            var dir = Path.GetDirectoryName(ConfigFilePath)!;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
    }
}
