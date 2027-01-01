using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

// The grass's Interaction Field in the Views pass (InteractionField): the Frame's Grass Contacts onto it in Prepare, and
// its pass of its own, before the Views read it.
internal sealed unsafe partial class ViewPass
{
    // Its own pass so the GPU timings name its cost ("grass interaction").
    public static void RecordInteraction(in PassContext pass) => ((ViewPass)pass.State!)._content.Interaction?.Record(pass.Commands, pass.Slot);

    // In Prepare, once the grass's Nodes are adopted and before its node table is written: the field follows the first
    // View's camera over the body whose grass draws, and takes the Frame's contacts.
    [HotPath]
    private void PrepareInteraction()
    {
        if (_content.Interaction is not { } field)
        {
            return;
        }

        var views = _content.Views;
        if (_content.Grass is not { HasNodes: true } grass || views.Count == 0)
        {
            field.Forget();
            return;
        }

        // On the body whose grass is nearest the camera: layers of one body share its centre, and so the field.
        var first = new CameraView(views[0].Camera, 1);
        GrassLayer? layer = null;
        GrassLayer? asked = null;
        double3 at = default;
        double3 point = default;
        var nearest = double.PositiveInfinity;
        foreach (var slice in grass.Drawn)
        {
            if (slice.Layer != asked)
            {
                asked = slice.Layer!;
                at = _content.ToCamera(first.Frame, asked.Centre.Frame).Apply(first.Origin) - asked.Centre.Offset;
            }

            var away = at - slice.Offset;
            var distance = (away.X * away.X) + (away.Y * away.Y) + (away.Z * away.Z);
            if (distance < nearest || layer is null)
            {
                (nearest, layer, point) = (distance, asked, at);
            }
        }

        var centre = layer!.Centre;
        field.Prepare(point, layer, _content.Time.GetTimestamp(), _content.Time);
        foreach (ref readonly var contact in _content.Contacts.Added)
        {
            var toLayer = _content.ToCamera(contact.Position.Frame, centre.Frame);
            var place = toLayer.Apply(contact.Position.Offset) - centre.Offset;

            // On a bridge or a roof, or in a cave, it isn't in the grass.
            if (!grass.Reaches(centre, place))
            {
                continue;
            }

            field.Press(place, toLayer.ApplyDirection(contact.Velocity), contact.Radius, contact.Weight);
        }
    }
}
