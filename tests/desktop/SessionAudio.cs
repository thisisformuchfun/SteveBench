using System.Runtime.InteropServices;

// Meter only the named process's render session on the default output. No microphone access.
internal static class SessionAudio
{
    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid cls,IntPtr outer,uint context,ref Guid iid,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DefaultDevice(IntPtr self,int flow,int role,out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Activate(IntPtr self,ref Guid iid,uint context,IntPtr parameters,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ObjectOut(IntPtr self,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IntOut(IntPtr self,out int result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Item(IntPtr self,int index,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Peak(IntPtr self,out float result);
    static T Method<T>(IntPtr self,int index) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self),index*IntPtr.Size));
    internal static float? Level(int pid)
    {
        var cls=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");var iid=new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
        var sm=new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");var sc=new Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D");
        var meter=new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");var ptrs=new List<IntPtr>();
        try
        {
            if(CoCreateInstance(ref cls,IntPtr.Zero,23,ref iid,out var en)<0)return null;ptrs.Add(en);
            if(Method<DefaultDevice>(en,4)(en,0,1,out var dev)<0)return null;ptrs.Add(dev);
            if(Method<Activate>(dev,3)(dev,ref sm,23,IntPtr.Zero,out var man)<0)return null;ptrs.Add(man);
            if(Method<ObjectOut>(man,5)(man,out var sessions)<0)return null;ptrs.Add(sessions);
            if(Method<IntOut>(sessions,3)(sessions,out int count)<0)return null;
            for(int i=0;i<count;i++)
            {
                if(Method<Item>(sessions,4)(sessions,i,out var raw)<0)continue;ptrs.Add(raw);
                if(Marshal.QueryInterface(raw,in sc,out var ctrl)<0)continue;ptrs.Add(ctrl);
                if(Method<IntOut>(ctrl,14)(ctrl,out int process)<0 || process!=pid)continue;
                if(Marshal.QueryInterface(raw,in meter,out var volume)<0)return null;ptrs.Add(volume);
                return Method<Peak>(volume,3)(volume,out float level)==0?level:null;
            }
            return 0;
        }
        finally{for(int i=ptrs.Count-1;i>=0;i--)Marshal.Release(ptrs[i]);}
    }
}
