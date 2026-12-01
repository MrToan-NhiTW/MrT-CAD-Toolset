using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace MedGas2024.Core
{
    // Steps of Drawing Cleanup (MRTCLEAN, also MRTZ0PL), remembered per Windows user.
    [DataContract]
    public sealed class DrawingCleanSettings
    {
        // Z=0 for LINE/polyline; LINE → LWPOLYLINE; object Lineweight (step 3); OVERKILL; PURGE.
        [DataMember] public bool Flatten=true,ToPolyline=true,LineweightByLayer=true,Overkill=true,Purge=true;
        // Step 3 choices (2.0.3.3): Lineweight to 0.00 mm instead of ByLayer; polyline Global width → 0.
        // Missing in older settings files, so they read as false (ByLayer, widths kept).
        [DataMember] public bool LineweightZero,WidthZero;
        // PURGE keeps unused layers, linetypes, blocks and styles of the Mr.T standard.
        [DataMember] public bool KeepMrT=true;
        public bool Any{get{return Flatten||ToPolyline||LineweightByLayer||WidthZero||Overkill||Purge;}}
        public DrawingCleanSettings Copy(){return (DrawingCleanSettings)MemberwiseClone();}
        public static string DefaultPath{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MrT","CADToolset","clean-settings.json");}}
        public static DrawingCleanSettings Load(string path)
        {
            try
            {
                if(path==null||!File.Exists(path)||new FileInfo(path).Length>20000)return new DrawingCleanSettings();
                using(var s=File.OpenRead(path))return (DrawingCleanSettings)new DataContractJsonSerializer(typeof(DrawingCleanSettings)).ReadObject(s)??new DrawingCleanSettings();
            }
            catch(Exception){return new DrawingCleanSettings();}
        }
        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var s=new MemoryStream()){new DataContractJsonSerializer(typeof(DrawingCleanSettings)).WriteObject(s,this);File.WriteAllBytes(path,s.ToArray());}
            }
            catch(Exception){}
        }
        // Names PURGE keeps when KeepMrT is on: "Mr.T Tên phòng", "Mr.T_PHONG", "MrT_…".
        public static bool IsMrT(string name)
        {
            var n=(name??"").Trim();
            return n.IndexOf("Mr.T",StringComparison.OrdinalIgnoreCase)>=0||n.StartsWith("MrT",StringComparison.OrdinalIgnoreCase);
        }
    }

    // What the Drawing Cleanup window shows before anything changes.
    public sealed class DrawingCleanPreview
    {
        public string Scope,Flatten,LineweightByLayer,LineweightZero,Width,Purge;
        // Why PURGE cannot run now (Block Editor, REFEDIT); null when it can.
        public string PurgeBlocked;
    }
}
