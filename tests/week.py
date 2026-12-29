"""The weekly card saved and copied through the real settings window, and the phone's QR codes read off the screen."""
import glob, os, shutil, subprocess, sys; sys.path[:0] = ["tests", ".scratch/pyqr"]
from mw import *
import zxingcpp; from PIL import Image
X = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else "src/Finishbell/bin/Debug/net10.0-windows10.0.22621.0/win-x64/Finishbell.exe"); E = dict(os.environ, FINISHBELL_HOME=HOME, FINISHBELL_TEST="1"); bad = []
def ok(n, y): print("ok  " if y else "BAD ", n); y or bad.append(n)
def ps(c): return subprocess.run(["powershell", "-NoProfile", "-STA", "-c", c], capture_output=True, text=True).stdout.strip()
def window(page): p = subprocess.Popen([X, "--settings", "--page", page], env=E); time.sleep(3.5); return p
def press_named(pid, name): return ps(f"Add-Type -A UIAutomationClient,UIAutomationTypes; $A=[Windows.Automation.AutomationElement]; $w=$A::RootElement.FindFirst('Children',(New-Object Windows.Automation.PropertyCondition($A::ProcessIdProperty,{pid}))); for($i=0;$i -lt 20;$i++){{ $b=$w.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition($A::NameProperty,'{name}'))); if($b){{break}}; Start-Sleep -Milliseconds 300 }}; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1; 'pressed'")
shutil.rmtree(HOME + "/pictures", ignore_errors=True); p = window("Week")
try:
    press_named(p.pid, "Save picture"); f = glob.glob(HOME + "/pictures/*.png"); ok("saved as a picture, 1080 by 1350", len(f) == 1 and Image.open(f[0]).size == (1080, 1350))
    if ps("Add-Type -A System.Windows.Forms; ([Windows.Forms.Clipboard]::GetDataObject().GetFormats() | ? { $_ -notmatch 'Text|String|Locale|OEM|HTML|Rich' }).Count") == "0": # only text on it, which can be put back
        ps(f"Get-Clipboard -Raw | Set-Content -NoNewline -Encoding UTF8 '{HOME}/clip.txt'"); press_named(p.pid, "Copy picture")
        got = ps("Add-Type -A System.Windows.Forms; $d=[Windows.Forms.Clipboard]::GetDataObject(); $s=$d.GetData('PNG'); $i=[Drawing.Image]::FromStream($s); \"$($i.Width) $([Windows.Forms.Clipboard]::GetFileDropList()[0])\""); ps(f"Get-Content -Raw -Encoding UTF8 '{HOME}/clip.txt' | Set-Clipboard"); os.remove(HOME + "/clip.txt")
        ok("copied both as a picture and as a file", got.startswith("1080 ") and os.path.isfile(got[5:]))
    else: print("skip copying: the clipboard holds something that could not be put back")
finally: p.kill()
s = call("GET", "/v1/settings"); call("POST", "/v1/settings", {"phone": True}); p = window("Away")
try:
    h = u.FindWindowW("FinishbellSettings", None); u.SetWindowPos(h, 0, 0, 0, 1125, 1700, 0x16); time.sleep(1)  # tall enough for both
    out = os.path.abspath(".scratch/away-"); [os.remove(x) for x in glob.glob(out + "*")]; subprocess.run([sys.executable, ".scratch/tb/cap.py", out, str(p.pid)], capture_output=True); f = glob.glob(out + "*")[0]
    codes = sorted(b.text for b in zxingcpp.read_barcodes(Image.open(f))); ok("the phone can scan both codes off the page", codes == ["https://play.google.com/store/apps/details?id=io.heckel.ntfy", f"ntfy://ntfy.sh/{s['phoneTopic']}?display=Finishbell"]); print("    ", [c.replace(s["phoneTopic"], "<topic>") for c in codes])
finally: p.kill(); call("POST", "/v1/settings", {"phone": False}); [os.remove(x) for x in glob.glob(out + "*")]
print("FAILED" if bad else "all good")
