using System.Runtime.InteropServices;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Ui;

namespace CaelithasEngine.UI;

// Hands one Frame of Dear ImGui draw data to a UI recorder: first the texture requests of ImGui 1.92's texture
// protocol (create, update, destroy), then every draw list. ImDrawVert and UiVertex share a layout, so vertices pass
// through without conversion. Texture ids are resolved per command at this point (ImDrawCmd::GetTexID), because a
// texture created this Frame gets its id only now. Allocates nothing.
internal static unsafe class ImGuiDrawData
{
    // ImGui's ImDrawCallback_ResetRenderState: "reset the render state", which the UI pass never changes.
    private const nint ResetRenderState = -8;

    static ImGuiDrawData()
    {
        if (sizeof(ImDrawVert) != sizeof(UiVertex))
        {
            throw new NotSupportedException($"ImDrawVert is {sizeof(ImDrawVert)} bytes and UiVertex {sizeof(UiVertex)}; the binding changed its vertex layout.");
        }
    }

    // How many frames ImGui must have stopped using a texture before it is destroyed: the Frames in flight plus the
    // one being built (research: imgui-backends.md section 7). The recorder defers the GPU free on top of this.
    public static int DestroyAfterUnusedFrames { get; } = Rendering.Swapchains.Swapchain.FramesInFlight + 1;

    [HotPath]
    public static void Record(ImDrawDataPtr data, IUiRecorder recorder)
    {
        UpdateTextures(data, recorder);
        recorder.Begin(data.DisplayPos, data.DisplaySize, data.TotalVtxCount, data.TotalIdxCount);
        var scale = data.FramebufferScale;
        var origin = data.DisplayPos;
        var lists = data.CmdLists.Span;
        for (var l = 0; l < lists.Length; l++)
        {
            var list = lists[l];
            recorder.AddList(MemoryMarshal.Cast<ImDrawVert, UiVertex>(list.VtxBuffer.Span), list.IdxBuffer.Span);
            var commands = list.CmdBuffer.Span;
            for (var c = 0; c < commands.Length; c++)
            {
                ref var command = ref commands[c];
                if (command.UserCallback != 0)
                {
                    // Our backend runs no native callbacks; ResetRenderState needs nothing, the others are skipped.
                    continue;
                }

                recorder.Draw(new UiDrawCommand(
                    Scissor(command.ClipRect, origin, scale, out var size),
                    size,
                    (int)(nint)command.GetTexID(),
                    (int)command.IdxOffset,
                    (int)command.ElemCount,
                    (int)command.VtxOffset));
            }
        }
    }

    // ImGui's clip rectangle is (left, top, right, bottom) in UI coordinates; the scissor is in target pixels.
    internal static int2 Scissor(float4 clip, float2 origin, float2 scale, out int2 size)
    {
        var x0 = (int)MathF.Floor((clip.X - origin.X) * scale.X);
        var y0 = (int)MathF.Floor((clip.Y - origin.Y) * scale.Y);
        var x1 = (int)MathF.Ceiling((clip.Z - origin.X) * scale.X);
        var y1 = (int)MathF.Ceiling((clip.W - origin.Y) * scale.Y);
        size = new int2(Math.Max(x1 - x0, 0), Math.Max(y1 - y0, 0));
        return new int2(x0, y0);
    }

    [HotPath]
    private static void UpdateTextures(ImDrawDataPtr data, IUiRecorder recorder)
    {
        if (data.Textures.IsNull())
        {
            return;
        }

        var textures = data.Textures.Value.Span;
        for (var i = 0; i < textures.Length; i++)
        {
            var texture = textures[i];
            switch (texture.Status)
            {
                case ImTextureStatus.WantCreate:
                    var id = recorder.CreateTexture(texture.Width, texture.Height);
                    Upload(recorder, texture, id, 0, 0, texture.Width, texture.Height);
                    texture.SetTexID(new ImTextureID(id));
                    texture.SetStatus(ImTextureStatus.OK);
                    break;
                case ImTextureStatus.WantUpdates:
                    var rect = texture.UpdateRect;
                    Upload(recorder, texture, (int)(nint)texture.TexID, rect.x, rect.y, rect.w, rect.h);
                    texture.SetStatus(ImTextureStatus.OK);
                    break;
                case ImTextureStatus.WantDestroy when texture.UnusedFrames >= DestroyAfterUnusedFrames:
                    // One ImGui made and dropped before it was ever handed over has no GPU texture to free.
                    if ((nint)texture.TexID != (nint)ImTextureID.Invalid)
                    {
                        recorder.DestroyTexture((int)(nint)texture.TexID);
                    }

                    texture.SetTexID(ImTextureID.Invalid);
                    texture.SetStatus(ImTextureStatus.Destroyed);
                    break;
            }
        }
    }

    private static void Upload(IUiRecorder recorder, ImTextureDataPtr texture, int id, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (texture.Format != ImTextureFormat.RGBA32)
        {
            throw new NotSupportedException($"The UI uploads RGBA32 textures only; set the font atlas's TexDesiredFormat to RGBA32, not {texture.Format}.");
        }

        var pitch = texture.GetPitch();
        var first = (byte*)texture.GetPixelsAt(x, y);
        var length = (pitch * (height - 1)) + (width * 4);
        recorder.UpdateTexture(id, x, y, width, height, new ReadOnlySpan<byte>(first, length), pitch);
    }
}
