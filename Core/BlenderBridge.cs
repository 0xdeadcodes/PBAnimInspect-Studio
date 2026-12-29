using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PBAnimStudio.Core;

/// <summary>
/// Live TCP JSON bridge to Blender addon on 127.0.0.1:9876 (compatible with PBEmoteStudio socket protocol).
/// Sends a self-contained PANM clip rig to Blender and pulls edited frame keyframes back without external scripts.
/// </summary>
public static class BlenderBridge
{
    public const int DefaultPort = 9876;

    public static async Task<(bool Ok, string Response)> SendCommandAsync(string type, object parameters, int port = DefaultPort)
    {
        try
        {
            using var tcp = new TcpClient();
            var connectTask = tcp.ConnectAsync("127.0.0.1", port);
            var completed = await Task.WhenAny(connectTask, Task.Delay(2500));
            if (completed != connectTask)
                return (false, $"Timeout menghubungi Blender di 127.0.0.1:{port}.");
            await connectTask;

            using var stream = tcp.GetStream();
            stream.ReadTimeout = 20000;
            stream.WriteTimeout = 5000;

            string req = JsonSerializer.Serialize(new { type, @params = parameters });
            byte[] reqBytes = Encoding.UTF8.GetBytes(req);
            await stream.WriteAsync(reqBytes);

            using var ms = new MemoryStream();
            byte[] buf = new byte[65536];
            while (true)
            {
                int n = await stream.ReadAsync(buf);
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                string txt = Encoding.UTF8.GetString(ms.ToArray());
                try
                {
                    using var doc = JsonDocument.Parse(txt);
                    return (true, txt);
                }
                catch (JsonException)
                {
                    // wait for remaining bytes of JSON message
                }
            }
            return (true, Encoding.UTF8.GetString(ms.ToArray()));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static Task<(bool Ok, string Response)> PingAsync(int port = DefaultPort) =>
        SendCommandAsync("execute_code", new { code = "import bpy; print('PBAnimStudio PING OK:', bpy.app.version_string)" }, port);

    public static async Task<(bool Ok, string Message)> SendClipAsync(PbAnimClip clip, int port = DefaultPort)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "PBAnimStudio");
        Directory.CreateDirectory(tempDir);
        string jsonPath = Path.Combine(tempDir, "live_send_clip.json");
        await File.WriteAllTextAsync(jsonPath, PbAnimFile.ExportClipJson(clip), new UTF8Encoding(false));

        string escaped = jsonPath.Replace("\\", "/");
        string py = $@"
import json, bpy
from mathutils import Quaternion, Vector

with open(r'{escaped}', 'r', encoding='utf-8') as f:
    data = json.load(f)

obj_name = 'PBAnim_Rig'
if obj_name in bpy.data.objects:
    bpy.data.objects.remove(bpy.data.objects[obj_name], do_unlink=True)
arm_data = bpy.data.armatures.new(obj_name + '_Data')
arm_obj = bpy.data.objects.new(obj_name, arm_data)
bpy.context.collection.objects.link(arm_obj)
bpy.context.view_layer.objects.active = arm_obj
arm_obj.select_set(True)

bpy.ops.object.mode_set(mode='EDIT')
for bname, head, tail in [
    ('RightHand', (0.04, 0.05, -0.02), (0.04, 0.17, -0.02)),
    ('LeftHand',  (-0.04, 0.05, -0.02), (-0.04, 0.17, -0.02)),
    ('SpinRight', (0.04, 0.05, 0.08), (0.04, 0.15, 0.08)),
    ('SpinLeft',  (-0.04, 0.05, 0.08), (-0.04, 0.15, 0.08)),
    ('Hinge',     (0.0, 0.0, 0.12), (0.0, 0.0, 0.22)),
]:
    eb = arm_data.edit_bones.new(bname)
    eb.head = head
    eb.tail = tail
bpy.ops.object.mode_set(mode='POSE')

scene = bpy.context.scene
frames = data.get('Frames', [])
fps = max(1, round((len(frames) - 1) / max(0.1, float(data.get('Duration', 3.0)))))
scene.render.fps = fps
scene.frame_start = 0
scene.frame_end = max(0, len(frames) - 1)

pb = arm_obj.pose.bones
for name in ('RightHand', 'LeftHand', 'SpinRight', 'SpinLeft', 'Hinge'):
    pb[name].rotation_mode = 'QUATERNION'

for i, fr in enumerate(frames):
    rq, rp = fr['RightQuat'], fr['RightPos']
    lq, lp = fr['LeftQuat'], fr['LeftPos']
    sr, sp = fr['SpinRightQuat'], fr['SpinRightPivot']
    sl, slp = fr['SpinLeftQuat'], fr['SpinLeftPivot']

    pb['RightHand'].location = Vector((rp[0], rp[1], rp[2]))
    pb['RightHand'].rotation_quaternion = Quaternion((rq[3], rq[0], rq[1], rq[2]))
    pb['RightHand'].keyframe_insert('location', frame=i)
    pb['RightHand'].keyframe_insert('rotation_quaternion', frame=i)

    pb['LeftHand'].location = Vector((lp[0], lp[1], lp[2]))
    pb['LeftHand'].rotation_quaternion = Quaternion((lq[3], lq[0], lq[1], lq[2]))
    pb['LeftHand'].keyframe_insert('location', frame=i)
    pb['LeftHand'].keyframe_insert('rotation_quaternion', frame=i)

    pb['SpinRight'].location = Vector((sp[0], sp[1], sp[2]))
    pb['SpinRight'].rotation_quaternion = Quaternion((sr[3], sr[0], sr[1], sr[2]))
    pb['SpinRight'].keyframe_insert('location', frame=i)
    pb['SpinRight'].keyframe_insert('rotation_quaternion', frame=i)

    pb['SpinLeft'].location = Vector((slp[0], slp[1], slp[2]))
    pb['SpinLeft'].rotation_quaternion = Quaternion((sl[3], sl[0], sl[1], sl[2]))
    pb['SpinLeft'].keyframe_insert('location', frame=i)
    pb['SpinLeft'].keyframe_insert('rotation_quaternion', frame=i)

    # Encode Blade/Rear/Latch degrees into Hinge location.xyz (degrees)
    pb['Hinge'].location = Vector((fr.get('BladeDeg', 0.0), fr.get('RearDeg', 0.0), fr.get('LatchDeg', 0.0)))
    pb['Hinge'].keyframe_insert('location', frame=i)

arm_obj['pbanim_name'] = data.get('Name', 'Clip')
arm_obj['pbanim_category'] = int(data.get('Category', 0))
arm_obj['pbanim_duration'] = float(data.get('Duration', 3.0))
arm_obj['pbanim_loop_start'] = float(data.get('LoopStart', 0.2))
arm_obj['pbanim_loop_end'] = float(data.get('LoopEnd', 0.7))
scene.frame_set(0)
print('PBAnimStudio: Sent', len(frames), 'frames ->', obj_name)
";
        return await SendCommandAsync("execute_code", new { code = py }, port);
    }

    public static async Task<(bool Ok, PbAnimClip? Clip, string Message)> PullClipAsync(PbAnimClip templateClip, int port = DefaultPort)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "PBAnimStudio");
        Directory.CreateDirectory(tempDir);
        string srcJson = Path.Combine(tempDir, "live_send_clip.json");
        string outJson = Path.Combine(tempDir, "live_pull_clip.json");
        await File.WriteAllTextAsync(srcJson, PbAnimFile.ExportClipJson(templateClip), new UTF8Encoding(false));

        string escSrc = srcJson.Replace("\\", "/");
        string escOut = outJson.Replace("\\", "/");
        string py = $@"
import json, bpy

arm = bpy.data.objects.get('PBAnim_Rig')
if arm is None:
    raise RuntimeError('PBAnim_Rig tidak ditemukan di scene Blender.')

with open(r'{escSrc}', 'r', encoding='utf-8') as f:
    data = json.load(f)

scene = bpy.context.scene
frames = data.get('Frames', [])
pb = arm.pose.bones
count = max(len(frames), scene.frame_end - scene.frame_start + 1)
new_frames = []

for i in range(count):
    scene.frame_set(scene.frame_start + i)
    base = dict(frames[min(i, len(frames) - 1)]) if frames else {{}}
    rq = pb['RightHand'].rotation_quaternion
    rp = pb['RightHand'].location
    lq = pb['LeftHand'].rotation_quaternion
    lp = pb['LeftHand'].location
    sr = pb['SpinRight'].rotation_quaternion
    sp = pb['SpinRight'].location
    sl = pb['SpinLeft'].rotation_quaternion
    slp = pb['SpinLeft'].location
    hl = pb['Hinge'].location

    base['RightQuat'] = [rq.x, rq.y, rq.z, rq.w]
    base['RightPos'] = [rp.x, rp.y, rp.z]
    base['LeftQuat'] = [lq.x, lq.y, lq.z, lq.w]
    base['LeftPos'] = [lp.x, lp.y, lp.z]
    base['SpinRightQuat'] = [sr.x, sr.y, sr.z, sr.w]
    base['SpinRightPivot'] = [sp.x, sp.y, sp.z]
    base['SpinLeftQuat'] = [sl.x, sl.y, sl.z, sl.w]
    base['SpinLeftPivot'] = [slp.x, slp.y, slp.z]
    base['BladeDeg'] = float(hl.x)
    base['RearDeg'] = float(hl.y)
    base['LatchDeg'] = float(hl.z)
    new_frames.append(base)

data['Frames'] = new_frames
with open(r'{escOut}', 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=2)
print('PBAnimStudio: Pulled', len(new_frames), 'frames')
";
        var (ok, resp) = await SendCommandAsync("execute_code", new { code = py }, port);
        if (!ok) return (false, null, resp);
        if (!File.Exists(outJson)) return (false, null, $"Blender merespons tetapi file hasil tidak ditemukan: {resp}");

        try
        {
            var pulled = PbAnimFile.ImportClipJson(await File.ReadAllTextAsync(outJson));
            return (true, pulled, $"Berhasil menarik {pulled.FrameCount} frame dari Blender.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }
}
