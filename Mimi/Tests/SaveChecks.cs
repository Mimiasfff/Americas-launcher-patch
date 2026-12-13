using System.IO.Compression;
using System.Text;
using Mimi;

static class SaveChecks
{
    const string Auto = "SARC0015~f3ad35e1a05a7da0";
    const string Manual = "SARC0000~f3a9b4e1a0576c96";
    const string Settings = "SettingsProfileSettings~0b4e25fca06268d0";
    static void Make(string root,string key,int version,byte marker)
    {
        string dir = Path.Combine(root,"0009000000000001","00000000-0000-0000-0000-00007952987a",key,"v"+version);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir,"0"),new byte[]{marker,1,2,3});
        byte[] header = new byte[296];
        Encoding.Unicode.GetBytes("Test save "+marker).CopyTo(header,36);
        File.WriteAllBytes(Path.Combine(dir,"1"),header);
        File.WriteAllBytes(Path.Combine(dir,"blobs"),BitConverter.GetBytes(2));
        using var w = new BinaryWriter(File.Create(Path.Combine(dir,"manifest")));
        foreach(string s in new[]{key.Split('~')[0],key.Split('~')[0],"Save Game Data","Save Game Header"})
        { w.Write(s.Length); w.Write(Encoding.UTF8.GetBytes(s)); }
    }
    static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return; }
        throw new Exception("Expected rejection");
    }
    static void Unrelated(string temp, string home, string zip)
    {
        var messy = Directory.CreateDirectory(Path.Combine(temp,"download","saves")).FullName;
        Make(messy,Auto,5,77);
        File.WriteAllBytes(Path.Combine(messy,"Mimi-Patcher-source git upload.zip"),new byte[]{80,75,5,6});
        File.WriteAllText(Path.Combine(messy,"desktop.ini"),"x");
        Directory.CreateDirectory(Path.Combine(messy,"Extracted","inner"));
        File.WriteAllText(Path.Combine(messy,"Extracted","inner","notes.txt"),"x");
        string before = SaveScannerHash(messy);
        var second = Path.Combine(temp,"second","7952987A","saves");
        Make(second,Manual,1,40);
        using (var mixed = GameSaves.ImportFolder(messy,home))
        {
            if (mixed.Skipped.Count != 3 || mixed.Save.Info.Slots.Count != 1 || mixed.Save.Info.FileCount != 4)
                throw new Exception("Unrelated items were not skipped");
            GameSaves.Install(GameSaves.Inspect(second),mixed.Save,false,()=>{});
        }
        var merged = GameSaves.Inspect(second);
        if (merged.Info.Slots.Count != 2 || Directory.EnumerateFileSystemEntries(second).Count() != 1
            || Directory.EnumerateFiles(second,"*",SearchOption.AllDirectories).Any(f => !Path.GetFileName(f).Equals("0") && !Path.GetFileName(f).Equals("1")
                && !Path.GetFileName(f).Equals("blobs") && !Path.GetFileName(f).Equals("manifest")))
            throw new Exception("Unrelated items reached the save folder");
        if (SaveScannerHash(messy) != before) throw new Exception("Import changed the source folder");
        var stray = Path.Combine(messy,"0009000000000001","stray.txt");
        File.WriteAllText(stray,"x");
        Reject(()=>GameSaves.ImportFolder(messy,home).Dispose());
        File.Delete(stray);
        File.WriteAllText(Path.Combine(messy,"0009000000000001","00000000-0000-0000-0000-00007952987a",Auto,"v5","extra"),"x");
        Reject(()=>GameSaves.ImportFolder(messy,home).Dispose());
        var mixedZip = Path.Combine(temp,"mixed.zip");
        File.Copy(zip,mixedZip);
        using (var bundle = ZipFile.Open(mixedZip,ZipArchiveMode.Update))
            foreach (var name in new[]{"saves/readme.txt","saves/Extracted/a.txt","saves/Extracted/b.txt"})
                using (var w = bundle.CreateEntry(name).Open()) w.WriteByte(32);
        using (var plain = GameSaves.OpenZip(zip))
        using (var withJunk = GameSaves.OpenZip(mixedZip))
            if (withJunk.Skipped.Count != 2 || withJunk.Save.Hash != plain.Save.Hash) throw new Exception("Unrelated ZIP entries were not skipped");
        Console.WriteLine("PASS: unrelated files and folders beside the profile are listed and skipped, folder and ZIP. Damaged profiles are still rejected.");
    }

    static string SaveScannerHash(string folder) => AmericasLauncher.Services.SaveScanner.ContentHash(folder);

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("mimi-tests-").FullName;
        try
        {
            var home = Path.Combine(temp,"7952987A","saves");
            var other = Path.Combine(temp,"other");
            var zip = Path.Combine(temp,"share.zip");
            Make(home,Auto,88,10); Make(home,Manual,1,11); Make(home,Settings,1,12);
            Make(other,Auto,3,99); Make(other,Settings,2,55);
            var initial = GameSaves.Inspect(home);
            GameSaves.Export(GameSaves.Inspect(other),zip);
            using var input = GameSaves.OpenZip(zip);
            if(input.Save.Info.FileCount != 4 || input.Save.Info.Slots.Count != 1)throw new Exception("Unexpected export");
            var parent=Directory.CreateDirectory(Path.Combine(temp,"export")).FullName;
            var outgoing=GameSaves.ExportFolder(GameSaves.Inspect(other),parent);
            if(outgoing!=Path.Combine(parent,"saves")) throw new Exception("Wrong export directory");
            using var folderImport=GameSaves.ImportFolder(outgoing,home);
            var folder=folderImport.Save;
            if(folder.Info.FileCount!=4 || folder.Info.Slots.Count!=1 || folder.Hash!=input.Save.Hash)
                throw new Exception("Exported folder is not equivalent to the story data");
            Reject(()=>GameSaves.ImportFolder(parent,home).Dispose());
            Reject(()=>GameSaves.ImportFolder(other,home).Dispose());
            Reject(()=>GameSaves.ImportFolder(Directory.GetDirectories(outgoing).Single(),home).Dispose());
            Reject(()=>GameSaves.ImportFolder(home,home).Dispose());
            Reject(()=>GameSaves.ExportFolder(initial,home));
            Reject(()=>GameSaves.ExportFolder(initial,parent));
            Reject(()=>GameSaves.ExportFolder(initial,outgoing));
            var target=Directory.CreateDirectory(Path.Combine(temp,"chosen","Saves")).FullName;
            if(GameSaves.ExportFolder(initial,target)!=target) throw new Exception("Existing empty folder export failed");
            using (var chosen=GameSaves.ImportFolder(target,home))
                if(chosen.Save.Info.Slots.Count!=2 || chosen.Skipped.Count!=0 || Directory.Exists(Path.Combine(target,"saves")))
                    throw new Exception("Existing empty folder export failed");
            Unrelated(temp,home,zip);
            var imported=GameSaves.Install(initial,folder,false,()=>{});
            var afterFolder=GameSaves.Inspect(home);
            if(!afterFolder.Info.Slots.Any(x=>x.Title.Contains("99")) || afterFolder.Info.Slots.Count!=2)
                throw new Exception("Folder import failed");
            GameSaves.Install(afterFolder,GameSaves.Inspect(imported),true,()=>{});
            if(GameSaves.Inspect(home).Hash!=initial.Hash || GameSaves.Inspect(outgoing).Hash!=folder.Hash)
                throw new Exception("Folder rollback or input preservation failed");
            Console.WriteLine("PASS: saves folder selection, wrong parent and subfolder rejection, direct folder export, import and restore.");
            Reject(()=>GameSaves.Export(initial,zip));
            Reject(()=>GameSaves.Export(initial,Path.Combine(home,"invalid.zip")));
            Reject(()=>GameSaves.Install(initial,input.Save,false,()=>throw new IOException("busy")));
            var backup = GameSaves.Install(initial,input.Save,false,()=>{});
            var result = GameSaves.Inspect(home);
            var preserved = Directory.GetFiles(home,"0",SearchOption.AllDirectories).Select(f=>File.ReadAllBytes(f)[0]).Order().ToArray();
            if (!preserved.SequenceEqual(new byte[]{11,12,99}) || result.Info.Slots.Count != 2) throw new Exception("Merge failed");
            if(GameSaves.Inspect(backup).Hash != initial.Hash) throw new Exception("Backup mismatch");
            Reject(()=>GameSaves.Install(result,input.Save,false,()=>{}));
            var next = GameSaves.Install(result,GameSaves.Inspect(backup),true,()=>{});
            if(GameSaves.Inspect(home).Hash!=initial.Hash || GameSaves.Inspect(next).Hash!=result.Hash) throw new Exception("Restore failed");
            foreach(var bad in new[]{"saves/../escape","saves/root.exe","saves/0009000000000001/00000000-0000-0000-0000-00007952987a/SARC0015~f3ad35e1a05a7da0/v1/0"})
            {
                var sample = Path.Combine(temp,Guid.NewGuid()+".zip");
                using(var bundle=ZipFile.Open(sample,ZipArchiveMode.Create)){ using var wr=bundle.CreateEntry(bad).Open();wr.WriteByte(32); }
                Reject(()=>{using var test=GameSaves.OpenZip(sample);});
            }
            var corrupt=Path.Combine(temp,"bad-crc.zip");
            byte[] bytes = File.ReadAllBytes(zip);
            int central = bytes.AsSpan().IndexOf(new byte[]{80,75,1,2});
            bytes[central+16]^=1;
            File.WriteAllBytes(corrupt,bytes);
            Reject(()=>{using var test=GameSaves.OpenZip(corrupt);});
            if(GameSaves.Inspect(home).Hash!=initial.Hash) throw new Exception("Save changed after rejected input");
            Console.WriteLine("PASS: export, import, version replacement, unrelated slots, settings, backup, restore, corrupt and unsafe ZIP rejection.");
        }
        finally { Directory.Delete(temp,true); }
    }
}
