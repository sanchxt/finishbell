# A window whose taskbar button fills up, the way installers and encoders do it. Usage: taskbar.ps1 <seconds> <title> [stop-at-percent]
param([int]$Seconds = 20, [string]$Title = "Filling", [int]$Until = 100)
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing @'
using System;using System.Runtime.InteropServices;using System.Windows.Forms;
[ComImport,Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface ITb{void HrInit();void a(IntPtr h);void b(IntPtr h);void c(IntPtr h);void d(IntPtr h);void e(IntPtr h,bool f);void SetProgressValue(IntPtr h,ulong c,ulong t);void SetProgressState(IntPtr h,int s);}
[ComImport,Guid("56fdf344-fd6d-11d0-958a-006097c9a090")] public class Tb{}
public static class Fill{ public static void Go(int sec,string title,int until){ var f=new Form{Text=title,Width=220,Height=90,StartPosition=FormStartPosition.Manual,Left=50,Top=600}; var t=(ITb)new Tb(); int n=0; var c=new Timer{Interval=sec*10};
 f.Shown+=(a,b)=>{ t.HrInit(); t.SetProgressState(f.Handle,2); c.Start(); }; c.Tick+=(a,b)=>{ if(++n>=until){ c.Stop(); f.Close(); return; } t.SetProgressValue(f.Handle,(ulong)n,100); }; Application.Run(f);} }
'@
[Fill]::Go($Seconds, $Title, $Until)
