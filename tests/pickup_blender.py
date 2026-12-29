"""A real Blender animation, cut off and continued. usage: pickup_blender.py before BLENDER | after   See pickup.py for how to restart in between."""
import subprocess
from pickup import *
H = os.path.join(S, "..", "src", "Finishbell", "bin", "Debug", "net10.0-windows10.0.22621.0", "win-x64", "bin", "finishbell.exe"); H = os.path.abspath(H); D = os.path.join(S, "again", "blend"); F = lambda: sorted(int(f[2:6]) for f in os.listdir(D) if f.startswith("f_"))
if sys.argv[1] == "before":
    os.makedirs(D, exist_ok=True); [os.remove(os.path.join(D, f)) for f in os.listdir(D)]; b = sys.argv[2]
    py = "import bpy;s=bpy.context.scene;s.render.engine='CYCLES';s.cycles.samples=48;s.render.resolution_x=640;s.render.resolution_y=360;s.frame_start=1;s.frame_end=14;s.render.filepath='//f_';s.render.image_settings.file_format='PNG';bpy.ops.wm.save_as_mainfile(filepath=r'%s')" % os.path.join(D, "cut.blend")
    subprocess.run([b, "-b", "--factory-startup", "--python-expr", py], capture_output=True)
    p = subprocess.Popen(f'"{H}" "{b}" -b cut.blend -a', cwd=D, env={**os.environ, "FINISHBELL_HOME": HOME}, creationflags=0x08000000); ok("some frames are done", until(lambda: len(F()) >= 4, 50), F()); time.sleep(1); subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
    print("     frames when cut off:", F()); open(os.path.join(D, "cut.txt"), "w").write(str(F()[-1]))
else:
    last = int(open(os.path.join(D, "cut.txt")).read()); n = until(note); row = next((r for r in n["rows"] if r[3] == "Continue"), n["rows"][0]); print("     ", row); ok("offers to continue", row[3] == "Continue" and "goes on from frame" in row[2], n); start = int(row[2].split()[-1]); ok("at the frame it was on", last <= start <= last + 1, (last, start))
    old = {f: os.path.getmtime(os.path.join(D, "f_%04d.png" % f)) for f in F() if f < start}; tap("note:restart", "note:restart:" + row[0]); ok("all 14 frames in the end", until(lambda: len(F()) == 14, 60), F()); time.sleep(1); ok("the earlier ones were not done again", all(os.path.getmtime(os.path.join(D, "f_%04d.png" % f)) == t for f, t in old.items()))
