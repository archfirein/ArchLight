using System;
using System.Collections.Generic;
using System.Linq;
using ArchLight;
using Ramp=ArchLight.GammaController.RAMP;

internal static class RecoveryTests
{
    private sealed class Monitor
    {
        internal DisplayTarget Target;
        internal Ramp Current,Original;
        internal int Writes;
        internal bool Readable=true,Writable=true,SilentlyReject;
    }

    private sealed class FakeDisplays : IDisplayGamma
    {
        internal readonly List<Monitor> Attached=new List<Monitor>();
        internal Monitor Add(int number,bool primary,string id)
        {
            var monitor=new Monitor {Target=new DisplayTarget("display"+number,id,primary),Current=MakeRamp(245-number*8)};
            monitor.Original=monitor.Current;
            Attached.Add(monitor);return monitor;
        }
        public DisplayTarget[] Connected() { return Attached.Select(monitor=>monitor.Target).ToArray(); }
        private Monitor Find(DisplayTarget display) { return Attached.Single(monitor=>monitor.Target==display); }
        public Ramp? Read(DisplayTarget display) { Monitor monitor=Find(display);return monitor.Readable?(Ramp?)monitor.Current:null; }
        public bool Write(DisplayTarget display,Ramp ramp)
        {
            Monitor monitor=Find(display);monitor.Writes++;
            if(!monitor.Writable)return false;
            if(!monitor.SilentlyReject)monitor.Current=ramp;
            return true;
        }
    }

    private static Ramp MakeRamp(int step)
    {
        var ramp=new Ramp {Red=new ushort[256],Green=new ushort[256],Blue=new ushort[256]};
        for(int i=0;i<256;i++)ramp.Red[i]=ramp.Green[i]=ramp.Blue[i]=(ushort)(i*step);
        return ramp;
    }

    private static int passed;
    private static void Check(bool result,string name)
    {
        if(!result)throw new InvalidOperationException(name);
        passed++;Console.WriteLine("PASS "+name);
    }

    private static void Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--read-only")
        {
            var windows=new WindowsDisplayGamma();
            foreach(DisplayTarget display in windows.Connected())
                Console.WriteLine("Windows display "+display.Name+", main="+display.Primary+", readable gamma="+windows.Read(display).HasValue);
            return;
        }

        var now=new DateTime(2026,11,28,0,0,0,DateTimeKind.Utc);
        Ramp target=GammaController.BuildRamp(3400,85);
        var fake=new FakeDisplays();
        Monitor first=fake.Add(1,true,"first"),second=fake.Add(2,false,"second"),third=fake.Add(3,false,"third");
        var session=new DisplayGammaSession(fake);
        session.Reconcile(null,false,now);
        Check(fake.Attached.All(monitor=>monitor.Writes==0),"disabled startup performs no display writes");
        DisplayGammaStatus status=session.Reconcile(target,false,now);
        Check(status.Selected==1 && status.Verified==1 && first.Writes==1 && second.Writes==0 && third.Writes==0,"the default applies only to the main display");
        status=session.Reconcile(target,true,now);
        Check(status.Selected==3 && status.Verified==3 && fake.Attached.All(monitor=>monitor.Writes==1),"all three extended displays are verified, without rewriting the first one");
        Monitor fourth=fake.Add(4,false,"fourth");
        status=session.Reconcile(target,true,now);
        Check(status.Selected==4 && status.Verified==4 && fourth.Writes==1,"hot-plugged displays join automatically without a three-display limit");
        status=session.Reconcile(target,false,now);
        Check(status.Verified==1 && new[]{second,third,fourth}.All(monitor=>GammaController.RampsMatch(monitor.Current,monitor.Original)),"switching to main display restores the individual extra profiles");
        status=session.Reconcile(null,false,now);
        Check(status.RestorePending==0 && fake.Attached.All(monitor=>GammaController.RampsMatch(monitor.Current,monitor.Original)),"turning off restores the captured main profile as well");

        first.Readable=false;second.Writable=false;third.SilentlyReject=true;
        int firstWrites=first.Writes,secondWrites=second.Writes;
        status=session.Reconcile(target,true,now);
        Check(status.Selected==4 && status.Verified==1 && first.Writes==firstWrites,"unreadable display is untouched, driver rejections are reported, other screens still work");
        session.Reconcile(target,true,now.AddMilliseconds(500));
        Check(second.Writes==secondWrites+1,"failed drivers back off instead of being hammered");
        first.Readable=true;second.Writable=true;third.SilentlyReject=false;
        status=session.Reconcile(target,true,now.AddSeconds(2));
        Check(status.Verified==4,"recovery resumes after read and write errors");
        second.Current=MakeRamp(250);
        Check(session.Reconcile(target,true,now.AddSeconds(3)).Verified==4 && GammaController.RampsMatch(second.Current,target),"overwritten filter is restored only on that display");
        third.Writable=false;
        Check(session.Reconcile(null,true,now.AddSeconds(4)).RestorePending==1,"a failed restore is retained and reported");
        third.Writable=true;
        Check(session.Reconcile(null,true,now.AddSeconds(6)).RestorePending==0 && GammaController.RampsMatch(third.Current,third.Original),"pending restore is retried");

        session.Reconcile(target,true,now.AddSeconds(7));
        fake.Attached.Remove(second);
        var replacement=fake.Add(2,false,"replacement");
        status=session.Reconcile(null,true,now.AddSeconds(7));
        Check(replacement.Writes==0 && status.RestorePending==0,"reusing a connector never applies the missing monitor's profile to a different monitor");
        fake.Attached.Remove(replacement);
        second.Target=new DisplayTarget("new-display-name","second",false);fake.Attached.Add(second);
        session.Reconcile(null,true,now.AddSeconds(8));
        Check(GammaController.RampsMatch(second.Current,second.Original),"reconnecting the same monitor restores its saved profile under a changed device name");

        var rounded=MakeRamp(180);rounded.Blue[255]+=256;
        Check(GammaController.RampsMatch(MakeRamp(180),rounded),"8-bit gamma quantization is tolerated");
        rounded.Blue[255]+=1;
        Check(!GammaController.RampsMatch(MakeRamp(180),rounded),"material gamma differences are detected");
        Console.WriteLine(passed+" display checks passed");
    }
}
