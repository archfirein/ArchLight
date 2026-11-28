using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Ramp = ArchLight.GammaController.RAMP;

namespace ArchLight
{
    internal sealed class DisplayTarget
    {
        internal readonly string Name, Key;
        internal readonly bool Primary, HasMonitorId;
        internal DisplayTarget(string name, string monitorId, bool primary)
        {
            Name=name; Primary=primary;
            HasMonitorId=!string.IsNullOrEmpty(monitorId);
            Key=HasMonitorId?monitorId:name;
        }
    }

    internal interface IDisplayGamma
    {
        DisplayTarget[] Connected();
        Ramp? Read(DisplayTarget display);
        bool Write(DisplayTarget display, Ramp ramp);
    }

    internal sealed class WindowsDisplayGamma : IDisplayGamma
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        private struct DisplayDevice
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Description;
            internal int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Key;
        }

        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool EnumDisplayDevices(string device, int index, ref DisplayDevice result, int flags);
        [DllImport("gdi32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr CreateDC(string driver, string device, string port, IntPtr configuration);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool GetDeviceGammaRamp(IntPtr dc, ref Ramp ramp);
        [DllImport("gdi32.dll")] private static extern bool SetDeviceGammaRamp(IntPtr dc, ref Ramp ramp);

        private static string MonitorId(string display)
        {
            for(int index=0;;index++)
            {
                var monitor=new DisplayDevice { Size=Marshal.SizeOf(typeof(DisplayDevice)) };
                if(!EnumDisplayDevices(display,index,ref monitor,1))return null;
                if((monitor.Flags&1)!=0 && !string.IsNullOrEmpty(monitor.Id))return monitor.Id;
            }
        }

        public DisplayTarget[] Connected()
        {
            // Enumerate on each pass so changes to the desktop are not hidden by a cached screen list.
            var result=new List<DisplayTarget>();
            for(int index=0;;index++)
            {
                var adapter=new DisplayDevice { Size=Marshal.SizeOf(typeof(DisplayDevice)) };
                if(!EnumDisplayDevices(null,index,ref adapter,0))break;
                if((adapter.Flags&1)!=0 && (adapter.Flags&8)==0)
                    result.Add(new DisplayTarget(adapter.Name,MonitorId(adapter.Name),(adapter.Flags&4)!=0));
            }
            return result.ToArray();
        }

        public Ramp? Read(DisplayTarget display)
        {
            if(display.HasMonitorId && !string.Equals(MonitorId(display.Name),display.Key,StringComparison.OrdinalIgnoreCase))return null;
            IntPtr dc=CreateDC("DISPLAY",display.Name,null,IntPtr.Zero);
            if(dc==IntPtr.Zero)return null;
            try
            {
                var ramp=new Ramp { Red=new ushort[256], Green=new ushort[256], Blue=new ushort[256] };
                return GetDeviceGammaRamp(dc,ref ramp)?(Ramp?)ramp:null;
            }
            finally { DeleteDC(dc); }
        }

        public bool Write(DisplayTarget display, Ramp ramp)
        {
            if(display.HasMonitorId && !string.Equals(MonitorId(display.Name),display.Key,StringComparison.OrdinalIgnoreCase))return false;
            IntPtr dc=CreateDC("DISPLAY",display.Name,null,IntPtr.Zero);
            if(dc==IntPtr.Zero)return false;
            try { return SetDeviceGammaRamp(dc,ref ramp); }
            finally { DeleteDC(dc); }
        }
    }

    internal struct DisplayGammaStatus
    {
        internal readonly int Selected, Verified, RestorePending;
        internal DisplayGammaStatus(int selected,int verified,int restorePending)
        { Selected=selected;Verified=verified;RestorePending=restorePending; }
    }

    internal sealed class DisplayGammaSession
    {
        private sealed class State
        {
            internal Ramp? Original;
            internal bool Touched, StableId, Restoring;
            internal DateTime RetryAt;
            internal int Failures;

            internal void Retry(DateTime now)
            {
                Failures=Math.Min(4,Failures+1);
                RetryAt=now.AddMilliseconds(500*(1<<Failures));
            }
            internal void Verified() { Failures=0;RetryAt=DateTime.MinValue; }
        }

        private readonly IDisplayGamma displays;
        private readonly Dictionary<string,State> states=new Dictionary<string,State>(StringComparer.OrdinalIgnoreCase);
        internal DisplayGammaSession(IDisplayGamma displays) { this.displays=displays; }

        internal DisplayGammaStatus Reconcile(Ramp? filter,bool allDisplays,DateTime now,bool closing=false)
        {
            if(!filter.HasValue && states.Count==0)return new DisplayGammaStatus();
            DisplayTarget[] connected=displays.Connected().GroupBy(display=>display.Key,StringComparer.OrdinalIgnoreCase)
                .Select(group=>group.OrderByDescending(display=>display.Primary).First()).ToArray();
            var connectedKeys=new HashSet<string>(connected.Select(display=>display.Key),StringComparer.OrdinalIgnoreCase);
            foreach(string key in states.Keys.Where(key=>!connectedKeys.Contains(key) && (!states[key].Touched || !states[key].StableId)).ToArray())
                states.Remove(key);

            int selected=0,verified=0,pending=0;
            foreach(DisplayTarget display in connected)
            {
                if(filter.HasValue && (allDisplays || display.Primary))continue;
                State state;
                if(!states.TryGetValue(display.Key,out state))continue;
                if(!state.Touched || TryRestore(display,state,now,closing))states.Remove(display.Key);
                else pending++;
            }
            if(!filter.HasValue)return new DisplayGammaStatus(0,0,pending);

            // Capture every selected output before changing any of them. Some drivers share a gamma ramp across outputs.
            var writes=new List<DisplayTarget>();
            foreach(DisplayTarget display in connected)
            {
                if(!allDisplays && !display.Primary)continue;
                selected++;
                State state;
                if(!states.TryGetValue(display.Key,out state))
                {
                    state=new State { StableId=display.HasMonitorId };
                    states.Add(display.Key,state);
                }
                if(state.Restoring){state.Restoring=false;state.Verified();}
                if(now<state.RetryAt)continue;
                Ramp? current=displays.Read(display);
                if(!current.HasValue){state.Retry(now);continue;}
                if(!GammaController.RampsMatch(current.Value,filter.Value))
                {
                    if(!state.Touched)state.Original=current;
                    writes.Add(display);
                    continue;
                }
                state.Verified();verified++;
            }
            foreach(DisplayTarget display in writes)
            {
                State state=states[display.Key];
                state.Touched=true;
                if(displays.Write(display,filter.Value) && Matches(display,filter.Value)){state.Verified();verified++;}
                else state.Retry(now);
            }
            return new DisplayGammaStatus(selected,verified,pending);
        }

        private bool TryRestore(DisplayTarget display,State state,DateTime now,bool closing)
        {
            // A restore must be attempted promptly even if applying the filter recently failed.
            if(!state.Restoring){state.Restoring=true;state.Verified();}
            if(!closing && now<state.RetryAt)return false;
            if(Matches(display,state.Original.Value) || displays.Write(display,state.Original.Value) && Matches(display,state.Original.Value))return true;
            state.Retry(now);
            return false;
        }

        private bool Matches(DisplayTarget display,Ramp expected)
        {
            Ramp? current=displays.Read(display);
            return current.HasValue && GammaController.RampsMatch(current.Value,expected);
        }
    }

    // All display I/O runs on one worker. Slider changes overwrite pending work instead of queuing slow driver calls.
    internal sealed class DisplayGammaWorker
    {
        private readonly DisplayGammaSession session=new DisplayGammaSession(new WindowsDisplayGamma());
        private readonly AutoResetEvent wake=new AutoResetEvent(false);
        private readonly object sync=new object();
        private Thread worker;
        private Ramp? target;
        private bool all,closing;
        private DisplayGammaStatus status;

        internal DisplayGammaStatus Status { get { lock(sync)return status; } }

        internal void Set(Ramp? ramp,bool allDisplays)
        {
            lock(sync)
            {
                if(closing)return;
                if(!ramp.HasValue && worker==null)return;
                target=ramp;all=allDisplays;
                if(worker==null)
                {
                    worker=new Thread(Run) { IsBackground=true,Name="ArchLight display worker" };
                    worker.Start();
                }
                wake.Set();
            }
        }

        private void Run()
        {
            for(;;)
            {
                Ramp? requested;bool selectAll,stop;
                lock(sync){requested=target;selectAll=all;stop=closing;}
                DisplayGammaStatus result;
                try { result=session.Reconcile(stop?null:requested,selectAll,DateTime.UtcNow,stop); }
                catch(Exception) { result=new DisplayGammaStatus(); }
                lock(sync)status=result;
                if(stop)return;
                wake.WaitOne(500);
            }
        }

        internal void Shutdown()
        {
            Thread active;
            lock(sync){if(closing)return;closing=true;active=worker;wake.Set();}
            if(active!=null)active.Join();
            wake.Dispose();
        }
    }
}
