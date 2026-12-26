using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// How far the ground moves in the picture when a generated body's ground changes, for the log of a trial (--body 47:trial): in
// pixels at the output's height, over places all around the eye from ten metres off to the horizon, wherever it looks.
internal readonly record struct GroundMotion(double Metres, double Middle, double Most95, double Most)
{
    private const int Ways = 48;
    private const int Steps = 60;

    // eye: the eye's place before and after, from the body's centre. perRadian: pixels a radian takes in the picture's middle.
    public static GroundMotion Of(ISurface before, ISurface after, double3 eye, double3 eyeAfter, double perRadian)
    {
        var up = eye / eye.Length();
        var side = double3.Cross(up, Math.Abs(up.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0));
        side /= side.Length();
        var other = double3.Cross(up, side);
        var farthest = Math.Acos(Math.Min(1, before.Radius / eye.Length())) + 0.02;
        var moves = new List<double>(Ways * Steps);
        var metres = 0.0;
        for (var way = 0; way < Ways; way++)
        {
            var (sin, cos) = Math.SinCos(way * 2 * Math.PI / Ways);
            var ahead = (side * cos) + (other * sin);
            for (var step = 0; step < Steps; step++)
            {
                var angle = 10 / before.Radius * Math.Pow(farthest * before.Radius / 10, step / (Steps - 1.0));
                var place = (up * Math.Cos(angle)) + (ahead * Math.Sin(angle));
                var (was, now) = (Seen(before, place), Seen(after, place));
                var ray = (place * (before.Radius + was)) - eye;
                if (double3.Dot(ray, place) >= 0)
                {
                    // It faces away: past the horizon, or higher than the eye.
                    continue;
                }

                var distance = ray.Length();
                ray /= distance;
                var move = (place * (now - was)) - (eyeAfter - eye);
                moves.Add((move - (ray * double3.Dot(move, ray))).Length() / distance * perRadian);
                metres = Math.Max(metres, Math.Abs(now - was));
            }
        }

        moves.Sort();
        return moves.Count == 0 ? default : new GroundMotion(metres, moves[moves.Count / 2], moves[(int)((moves.Count - 1) * 0.95)], moves[^1]);

        // Of land under the sea the sea is seen.
        static double Seen(ISurface surface, double3 place) => Math.Max(surface.Sample(place).Height, surface.SampleLiquid(place).Level);
    }
}
