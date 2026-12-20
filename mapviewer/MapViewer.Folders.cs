using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NpcViewer
{
    /// <summary>
    /// Maps from any folder or file (added 2026-12-20): "Open folder..." lists every map archive (NMLL / NMLB holding a scene list or shapes)
    /// in a folder and the folders under it, "Open file..." one archive. The folders are remembered in dev/MapFolders.json and listed again
    /// the next time the viewer starts. Search finds them by their folder's name.
    /// </summary>
    sealed partial class MapForm
    {
        string foldersFile;
        List<string> pickedFolders = new List<string>();

        /// <summary>The two buttons above the map list.</summary>
        Control FolderBar()
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(2), WrapContents = false };
            var folder = new Button { Text = "Open folder...", AutoSize = true };
            var file = new Button { Text = "Open file...", AutoSize = true };
            folder.Click += (s, e) => PickFolder();
            file.Click += (s, e) => PickFile();
            bar.Controls.Add(folder);
            bar.Controls.Add(file);
            return bar;
        }

        /// <summary>At start: the folders picked before.</summary>
        void AddPickedFolders(List<MapRow> list)
        {
            foldersFile = Path.Combine(devDir, "MapFolders.json");
            try { if (File.Exists(foldersFile)) pickedFolders = new JavaScriptSerializer().Deserialize<List<string>>(File.ReadAllText(foldersFile)) ?? pickedFolders; } catch (Exception) { }
            foreach (var dir in pickedFolders.ToList())
                if (Directory.Exists(dir)) AddMapsIn(dir, list);
        }

        void PickFolder()
        {
            using (var pick = new FolderBrowserDialog { Description = "Pick a folder with map files (its folders are looked in too)", ShowNewFolderButton = false })
            {
                if (pickedFolders.Count > 0 && Directory.Exists(pickedFolders.Last())) pick.SelectedPath = pickedFolders.Last();
                if (pick.ShowDialog(this) != DialogResult.OK) return;
                var found = AddMapsIn(pick.SelectedPath, rows);
                if (found.Count == 0) { MessageBox.Show(this, "No map files in " + pick.SelectedPath + " or the folders under it.", Text); return; }
                if (!pickedFolders.Contains(pick.SelectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    pickedFolders.Add(pick.SelectedPath);
                    try { File.WriteAllText(foldersFile, new JavaScriptSerializer().Serialize(pickedFolders)); } catch (Exception) { }
                }
                ShowFound(found, Path.GetFileName(pick.SelectedPath));
            }
        }

        void PickFile()
        {
            using (var pick = new OpenFileDialog { Title = "Pick a map file", Filter = "Map files (*.nbl and the PC's unnamed files)|*.*" })
            {
                if (pickedFolders.Count > 0 && Directory.Exists(pickedFolders.Last())) pick.InitialDirectory = pickedFolders.Last();
                if (pick.ShowDialog(this) != DialogResult.OK) return;
                var row = rows.FirstOrDefault(r => string.Equals(r.Path, pick.FileName, StringComparison.OrdinalIgnoreCase)) ?? MapRowOf(pick.FileName, Path.GetFileName(Path.GetDirectoryName(pick.FileName)));
                if (row == null) { MessageBox.Show(this, Path.GetFileName(pick.FileName) + " isn't a map file (no scene list or shapes in it).", Text); return; }
                if (!rows.Contains(row)) rows.Add(row);
                ShowFound(new List<MapRow> { row }, "");
            }
        }

        /// <summary>Clears the search so the new maps show, and opens the first.</summary>
        void ShowFound(List<MapRow> found, string folder)
        {
            search.Text = "";
            Fill();
            maps.SelectedItem = found[0];
            info.Text = found.Count + " map file" + (found.Count == 1 ? "" : "s") + (folder.Length > 0 ? " in " + folder : "") + ". Type the folder's name in Search to list only these.\r\n" + info.Text;
        }

        /// <summary>Every map archive in a folder and under it, not already listed.</summary>
        List<MapRow> AddMapsIn(string dir, List<MapRow> list)
        {
            var found = new List<MapRow>();
            IEnumerable<string> files;
            try { files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(p => p); } catch (Exception) { return found; }
            foreach (var path in files)
            {
                if (list.Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                var row = MapRowOf(path, Path.GetFileName(Path.GetDirectoryName(path)));
                if (row == null) continue;
                list.Add(row);
                found.Add(row);
            }
            return found;
        }

        /// <summary>A row for one file if it is a map archive: an NMLL (PC) or NMLB (360) with a scene list or shapes in it, else null.</summary>
        static MapRow MapRowOf(string path, string folder)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Length < 0x800 || fi.Length > 400 << 20) return null;
                var head = new byte[4];
                using (var fs = fi.OpenRead()) fs.Read(head, 0, 4);
                string magic = System.Text.Encoding.ASCII.GetString(head);
                if (magic != "NMLL" && magic != "NMLB") return null;
                var nbl = Nbl.Read(File.ReadAllBytes(path), namesOnly: true);
                var shapes = nbl.Files.Where(f => Model.IsShape(f.Name)).Select(f => f.Name.Substring(0, f.Name.Length - 4)).ToList();
                if (shapes.Count == 0) return null;
                string name = Path.GetFileName(path);
                if (magic == "NMLB" && name.StartsWith("xf_sn_") && name.EndsWith(".nbl"))
                    return new MapRow { Path = path, File = Path.GetFileNameWithoutExtension(path), Folder = folder };      // a 360 map file: named as the game's own
                return new MapRow { Path = path, File = name, Folder = folder, Pc = true, Label = PcLabel(shapes) };
            }
            catch (Exception) { return null; }
        }
    }
}
