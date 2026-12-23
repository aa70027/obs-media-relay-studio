using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Zrmm
{
    internal sealed class RemoteCommand
    {
        public long id { get; set; }
        public string action { get; set; }
        public string source_id { get; set; }
        public Dictionary<string, object> payload { get; set; }
        public Dictionary<string, object> response { get; set; }
        public bool ok { get; set; }
        public string message { get; set; }
        private static readonly string PathName = Path.Combine(Settings.Folder, "remote-command.json");
        public static RemoteCommand Load()
        {
            try { return new JavaScriptSerializer().Deserialize<RemoteCommand>(File.ReadAllText(PathName)); }
            catch (Exception) { return null; }
        }
        public void Save()
        {
            File.WriteAllText(PathName + ".new", new JavaScriptSerializer().Serialize(this));
            if (File.Exists(PathName)) File.Replace(PathName + ".new", PathName, null);
            else File.Move(PathName + ".new", PathName);
        }
    }
}
