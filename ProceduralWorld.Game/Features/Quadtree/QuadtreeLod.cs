using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Planet;

namespace ProceduralWorld.Features.Quadtree;

/// <summary>
/// Builds the visible set of quadcube leaf patches using camera-distance LOD,
/// exact bounding-cone horizon culling, and conservative frustum culling.
///
/// Split priority is driven by Euclidean distance from the camera to the closest
/// point on the patch (including clamped cube-face UV projection so low-altitude
/// cameras directly above a large patch refine immediately).
/// </summary>
public sealed class QuadtreeLod
{
    struct Candidate
    {
        public QuadPatchId Id;
        public float Error;
    }

    readonly struct Frustum
    {
        public readonly Vector3 CamPos;
        public readonly Vector3 Forward;
        public readonly Vector3 LeftNormal;
        public readonly Vector3 RightNormal;
        public readonly Vector3 TopNormal;
        public readonly Vector3 BottomNormal;

        public Frustum(Vector3 camPos, Vector3 fwd, Vector3 right, Vector3 up, float tanHalfFovY, float aspect)
        {
            CamPos = camPos;
            Forward = fwd;
            float tanHalfFovX = tanHalfFovY * aspect;

            // Inward-pointing unit normals for the 4 side frustum planes passing through CamPos.
            LeftNormal = Vector3.Normalize(fwd * tanHalfFovX + right);
            RightNormal = Vector3.Normalize(fwd * tanHalfFovX - right);
            BottomNormal = Vector3.Normalize(fwd * tanHalfFovY + up);
            TopNormal = Vector3.Normalize(fwd * tanHalfFovY - up);
        }

        public bool IntersectsSphere(Vector3 center, float radius)
        {
            Vector3 rel = center - CamPos;
            if (Vector3.Dot(rel, Forward) < -radius)
                return false;
            if (Vector3.Dot(rel, LeftNormal) < -radius)
                return false;
            if (Vector3.Dot(rel, RightNormal) < -radius)
                return false;
            if (Vector3.Dot(rel, BottomNormal) < -radius)
                return false;
            if (Vector3.Dot(rel, TopNormal) < -radius)
                return false;
            return true;
        }
    }

    readonly List<Candidate> _heap = new(512);

    public void CollectLeaves(
        CameraPose camera,
        in PlanetParams planet,
        in QuadtreeParams qt,
        int screenWidth,
        int screenHeight,
        List<QuadPatchId> leaves)
    {
        leaves.Clear();
        _heap.Clear();

        QuadtreeParams p = qt.Clamp();
        camera.GetBasis(out Vector3 camPos, out Vector3 forward, out Vector3 right, out Vector3 up);

        float aspect = screenWidth / MathF.Max(1.0f, screenHeight);
        float tanHalfFov = MathF.Tan(camera.FovDegrees * 0.5f * (MathF.PI / 180f));
        float pixelsPerWorldAtUnitDepth = screenHeight / MathF.Max(1e-4f, 2.0f * tanHalfFov);

        float minR = MathF.Min(planet.Radius + planet.SeaLevel, planet.Radius - MathF.Abs(planet.Amplitude));
        float maxR = planet.Radius + MathF.Max(MathF.Abs(planet.Amplitude), MathF.Abs(planet.SeaLevel));
        float midR = 0.5f * (minR + maxR);
        float reliefMargin = MathF.Max(1.0f, maxR - minR);

        // Transform camera into planet-local space using the exact same rotation convention
        // as PlanetMath.EstimateSurfaceAltitude and planet.frag:toPlanetLocal.
        Vector3 localCam = camPos;
        Vector3 localFwd = forward;
        Vector3 localRight = right;
        Vector3 localUp = up;
        if (MathF.Abs(planet.RotationAngle) > 1e-6f)
        {
            float c = MathF.Cos(planet.RotationAngle);
            float s = MathF.Sin(planet.RotationAngle);
            localCam = ToPlanetLocal(camPos, c, s);
            localFwd = ToPlanetLocal(forward, c, s);
            localRight = ToPlanetLocal(right, c, s);
            localUp = ToPlanetLocal(up, c, s);
        }

        float camDist = localCam.Length();
        Vector3 camDir = camDist > 1e-4f ? localCam / camDist : Vector3.UnitZ;

        // Exact conservative horizon angle from camDir:
        // Any point on the sphere (up to maxR) beyond this angular distance from camDir
        // is guaranteed occluded by the planet's inner sphere (minR).
        float horizonAngle = camDist <= minR
            ? MathF.PI
            : MathF.Acos(Math.Clamp(minR / camDist, -1f, 1f))
              + MathF.Acos(Math.Clamp(minR / MathF.Max(minR, maxR), -1f, 1f))
              + 0.04f;

        var frustum = new Frustum(localCam, localFwd, localRight, localUp, tanHalfFov, aspect);

        for (int f = 0; f < CubeFaceMath.FaceCount; f++)
        {
            var root = new QuadPatchId((CubeFace)f, 0, 0, 0);
            TryPushNode(root, localCam, camDir, horizonAngle, frustum, midR, maxR, reliefMargin, pixelsPerWorldAtUnitDepth, p.PatchResolution);
        }

        while (_heap.Count > 0)
        {
            Candidate worst = HeapPop(_heap);

            bool underThreshold = worst.Error <= p.LodFactor;
            bool atMaxDepth = worst.Id.Level >= p.MaxDepth;
            bool budgetFull = leaves.Count + _heap.Count + 3 > p.MaxLeaves;

            // In a max-heap, once the worst node is under threshold, every remaining node is too.
            if (underThreshold)
            {
                leaves.Add(worst.Id);
                while (_heap.Count > 0)
                    leaves.Add(HeapPop(_heap).Id);
                break;
            }

            if (atMaxDepth)
            {
                leaves.Add(worst.Id);
                continue;
            }

            if (budgetFull)
            {
                leaves.Add(worst.Id);
                while (_heap.Count > 0)
                    leaves.Add(HeapPop(_heap).Id);
                break;
            }

            int childLevel = worst.Id.Level + 1;
            int childX = worst.Id.X * 2;
            int childY = worst.Id.Y * 2;
            TryPushNode(new QuadPatchId(worst.Id.Face, childLevel, childX, childY), localCam, camDir, horizonAngle, frustum, midR, maxR, reliefMargin, pixelsPerWorldAtUnitDepth, p.PatchResolution);
            TryPushNode(new QuadPatchId(worst.Id.Face, childLevel, childX + 1, childY), localCam, camDir, horizonAngle, frustum, midR, maxR, reliefMargin, pixelsPerWorldAtUnitDepth, p.PatchResolution);
            TryPushNode(new QuadPatchId(worst.Id.Face, childLevel, childX, childY + 1), localCam, camDir, horizonAngle, frustum, midR, maxR, reliefMargin, pixelsPerWorldAtUnitDepth, p.PatchResolution);
            TryPushNode(new QuadPatchId(worst.Id.Face, childLevel, childX + 1, childY + 1), localCam, camDir, horizonAngle, frustum, midR, maxR, reliefMargin, pixelsPerWorldAtUnitDepth, p.PatchResolution);
        }
    }

    static Vector3 ToPlanetLocal(Vector3 v, float c, float s) =>
        new(v.X * c - v.Z * s, v.Y, v.X * s + v.Z * c);

    void TryPushNode(
        in QuadPatchId id,
        Vector3 localCam,
        Vector3 camDir,
        float horizonAngle,
        in Frustum frustum,
        float midR,
        float maxR,
        float reliefMargin,
        float pixelsPerWorldAtUnitDepth,
        int patchResolution)
    {
        double size = 2.0 / (1 << id.Level);
        double u0 = -1.0 + id.X * size;
        double v0 = -1.0 + id.Y * size;
        double uMid = u0 + size * 0.5;
        double vMid = v0 + size * 0.5;

        Vector3 dCenter = CubeFaceMath.UvToSphere(id.Face, uMid, vMid);
        Vector3 d00 = CubeFaceMath.UvToSphere(id.Face, u0, v0);
        Vector3 d10 = CubeFaceMath.UvToSphere(id.Face, u0 + size, v0);
        Vector3 d01 = CubeFaceMath.UvToSphere(id.Face, u0, v0 + size);
        Vector3 d11 = CubeFaceMath.UvToSphere(id.Face, u0 + size, v0 + size);

        // 1. Exact bounding-cone horizon cull:
        //    A spherical quad's furthest point from its center is always one of its 4 corners.
        float minDot = MathF.Min(
            MathF.Min(Vector3.Dot(dCenter, d00), Vector3.Dot(dCenter, d10)),
            MathF.Min(Vector3.Dot(dCenter, d01), Vector3.Dot(dCenter, d11)));
        float patchAngularRadius = MathF.Acos(Math.Clamp(minDot, -1f, 1f));
        float camAngle = MathF.Acos(Math.Clamp(Vector3.Dot(dCenter, camDir), -1f, 1f));
        if (camAngle > patchAngularRadius + horizonAngle)
            return;

        // 2. Conservative bounding-sphere frustum cull:
        Vector3 pCenter = dCenter * midR;
        Vector3 p00 = d00 * maxR;
        Vector3 p10 = d10 * maxR;
        Vector3 p01 = d01 * maxR;
        Vector3 p11 = d11 * maxR;

        float boundSq = MathF.Max(
            MathF.Max((p00 - pCenter).LengthSquared(), (p10 - pCenter).LengthSquared()),
            MathF.Max((p01 - pCenter).LengthSquared(), (p11 - pCenter).LengthSquared()));
        float boundRadius = MathF.Sqrt(boundSq) + reliefMargin * 1.5f;
        if (!frustum.IntersectsSphere(pCenter, boundRadius))
            return;

        // 3. Camera-distance LOD error in projected pixels per quad (not per whole patch):
        //    At starting orbit distance (~13.6k km AGL) with res=16, L0 quads are ~55 px,
        //    so L0 is used in orbit and refines smoothly down to ~19 m quads at 500 m AGL.
        float distSq = (localCam - pCenter).LengthSquared();
        distSq = MathF.Min(distSq, (localCam - p00).LengthSquared());
        distSq = MathF.Min(distSq, (localCam - p10).LengthSquared());
        distSq = MathF.Min(distSq, (localCam - p01).LengthSquared());
        distSq = MathF.Min(distSq, (localCam - p11).LengthSquared());

        // When the camera is above the interior of a large patch (low altitude),
        // project camDir onto this face and clamp to the patch's UV square.
        if (CubeFaceMath.TryProjectToFaceUv(id.Face, camDir, out float uCam, out float vCam))
        {
            double uClamp = Math.Clamp((double)uCam, u0, u0 + size);
            double vClamp = Math.Clamp((double)vCam, v0, v0 + size);
            Vector3 pClosest = CubeFaceMath.UvToSphere(id.Face, uClamp, vClamp) * midR;
            distSq = MathF.Min(distSq, (localCam - pClosest).LengthSquared());
        }

        float dist = MathF.Max(0.05f, MathF.Sqrt(distSq));

        // UV-uniform quad world size avoids cube-corner vs face-center bias.
        float quadWorldSize = ((float)size * midR) / MathF.Max(1, patchResolution);
        float error = quadWorldSize * pixelsPerWorldAtUnitDepth / dist;

        HeapPush(_heap, new Candidate { Id = id, Error = error });
    }

    static void HeapPush(List<Candidate> heap, Candidate value)
    {
        heap.Add(value);
        int i = heap.Count - 1;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (heap[parent].Error >= heap[i].Error)
                break;
            (heap[parent], heap[i]) = (heap[i], heap[parent]);
            i = parent;
        }
    }

    static Candidate HeapPop(List<Candidate> heap)
    {
        Candidate root = heap[0];
        int last = heap.Count - 1;
        heap[0] = heap[last];
        heap.RemoveAt(last);

        int i = 0;
        while (true)
        {
            int left = i * 2 + 1;
            if (left >= heap.Count)
                break;
            int right = left + 1;
            int largest = right < heap.Count && heap[right].Error > heap[left].Error ? right : left;
            if (heap[i].Error >= heap[largest].Error)
                break;
            (heap[i], heap[largest]) = (heap[largest], heap[i]);
            i = largest;
        }

        return root;
    }
}
