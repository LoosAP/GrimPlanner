using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Painting;

namespace GrimPlanner.Core.Kitbash;

/// <summary>The two halves of a learned joint: a socket on the parent part and one on the child part.</summary>
public sealed record LearnedJoint(Socket Parent, Socket Child);

/// <summary>A learned joint between two parts of a build: <see cref="Child"/> hangs from <see cref="Parent"/>.</summary>
public sealed record JointChoice(BuildNode Parent, Socket ParentSocket, BuildNode Child, Socket ChildSocket);

/// <summary>
/// Joints taught by hand. Modular xenos and vehicle kits have no flat cut faces, so
/// <see cref="SocketFinder"/> finds nothing to snap (a Tyranid "Angry Dinosaur with Guns" built from
/// legs, torso, head and arms became a pile). When the user has put a part where it belongs on
/// another, <see cref="Learn"/> remembers that placement as a pair of sockets, one saved with each part;
/// a later build that adds the same two parts puts them together the same way.
/// <para>
/// The sockets are ordinary <see cref="SocketKind.Custom"/> sockets labelled
/// "joint:&lt;id&gt;:parent" and "joint:&lt;id&gt;:child", where the id comes from the two part keys: the
/// same id on both halves says which sockets belong together, the role says which side hangs (a
/// spine segment taught onto a copy of itself keeps both halves in one list). Auto-snap never
/// picks a Custom socket, so a learned joint only works through <see cref="Choose"/>.
/// </para>
/// </summary>
public static class JointMemory
{
    public const string LabelPrefix = "joint:";
    private const string ParentRole = ":parent";
    private const string ChildRole = ":child";

    /// <summary>Points this much further apart than the closest pair still count as the contact.</summary>
    public const float ContactBandMm = 0.5f;
    /// <summary>Parts closer than this are searched point by point; further apart, a thinned-out search finds the contact.</summary>
    public const float NearMm = 2f;
    /// <summary>A part whose surface comes this close to the taught part rests on it (not <see cref="KitFitter.TouchMm"/>).</summary>
    public const float TouchingGapMm = 2f;
    // vertices sampled for a contact (big triangles add more points): the child's are looked up one by one
    private const int ChildPoints = 2000;
    private const int ParentPoints = 10000;

    /// <summary>A socket that is one half of a learned joint.</summary>
    public static bool IsJoint(Socket socket) => IsJoint(socket.Label);

    /// <summary>A socket label (e.g. of a <see cref="SocketRef"/>) that names one half of a learned joint.</summary>
    public static bool IsJoint(string? label) => label?.StartsWith(LabelPrefix, StringComparison.Ordinal) == true;

    /// <summary>The joint id of two parts: the same pair always gets the same id, so teaching it again replaces it.</summary>
    public static string IdOf(string parentKey, string childKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(parentKey + "|" + childKey));
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    public static string ParentLabel(string id) => LabelPrefix + id + ParentRole;

    public static string ChildLabel(string id) => LabelPrefix + id + ChildRole;

    /// <summary>The id a joint socket belongs to, or null for any other socket.</summary>
    public static string? IdOf(Socket socket)
    {
        if (!IsJoint(socket))
        {
            return null;
        }
        var rest = socket.Label![LabelPrefix.Length..];
        var role = rest.LastIndexOf(':');
        return role > 0 ? rest[..role] : null;
    }

    private static bool IsParentHalf(Socket socket) => IsJoint(socket) && socket.Label!.EndsWith(ParentRole, StringComparison.Ordinal);

    private static bool IsChildHalf(Socket socket) => IsJoint(socket) && socket.Label!.EndsWith(ChildRole, StringComparison.Ordinal);

    /// <summary>
    /// Learns how the child part sits on the parent part (both at their build-space transforms).
    /// The child's socket sits where the two parts meet, its normal pointing from the child's middle
    /// to that point and its up along build +Z; the parent's socket is the same frame carried into the
    /// parent's space with the normal turned round. Mating the child socket onto the parent socket
    /// (<see cref="Mating.ChildTransform"/>, no roll) then gives exactly the taught placement: with
    /// child frame Fc, relative placement T and the half turn H, the parent frame is H·Fc·T, so
    /// Fc⁻¹·H·(H·Fc·T) = T because H·H = I. Where the sockets sit only matters for what the user sees;
    /// the placement is exact whatever the contact point.
    /// </summary>
    public static LearnedJoint Learn(string childKey, MeshData childMesh, Matrix4x4 childWorld, string parentKey, MeshData parentMesh, Matrix4x4 parentWorld)
    {
        if (!IsFinite(childWorld) || !IsFinite(parentWorld))
        {
            throw new InvalidOperationException("a part's placement is not a number (broken transform)");
        }
        if (!Matrix4x4.Invert(childWorld, out var childInverse) || !Matrix4x4.Invert(parentWorld, out var parentInverse))
        {
            throw new InvalidOperationException("a part's placement can't be undone (zero scale)");
        }
        var childPoints = Surface(childMesh, childWorld, ChildPoints);
        var parentPoints = Surface(parentMesh, parentWorld, ParentPoints);
        var childMiddle = Middle(childPoints);
        var contact = Contact(childPoints, parentPoints)?.Point ?? (childMiddle + Middle(parentPoints)) / 2;
        var outward = contact - childMiddle;
        if (outward.LengthSquared() < 1e-6f)
        {
            outward = Middle(parentPoints) - childMiddle;
        }
        if (outward.LengthSquared() < 1e-6f)
        {
            outward = -Vector3.UnitZ;
        }
        var id = IdOf(parentKey, childKey);
        var child = new Socket(SocketKind.Custom, Vector3.Transform(contact, childInverse), Vector3.TransformNormal(outward, childInverse),
            Vector3.TransformNormal(Vector3.UnitZ, childInverse), ChildLabel(id)).Normalized();
        var relative = childWorld * parentInverse;
        var carried = Mating.Transform(child, relative);
        var parent = (carried with { Normal = -carried.Normal, Label = ParentLabel(id) }).Normalized();
        return new LearnedJoint(parent, child);
    }

    /// <summary>
    /// Where two parts meet, in build space: the middle of the closest point pairs between them
    /// (within <see cref="ContactBandMm"/> of the closest), and how far apart they are there. Null
    /// when either part has no points, or when they are further apart than <paramref name="maxGap"/>.
    /// </summary>
    public static (Vector3 Point, float Gap)? Contact(Vector3[] childPoints, Vector3[] parentPoints, float maxGap = float.MaxValue)
    {
        if (childPoints.Length == 0 || parentPoints.Length == 0)
        {
            return null;
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in parentPoints)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        // nearest first by the distance to the parent's box, which no pair can beat: the points far
        // from the parent are never looked up (far outside its grid each lookup scans every point)
        var order = Enumerable.Range(0, childPoints.Length).Select(i => (Index: i, Box: Vector3.Distance(childPoints[i], Vector3.Clamp(childPoints[i], min, max))))
            .OrderBy(e => e.Box).ToList();
        if (order[0].Box > maxGap)
        {
            return null;
        }
        var grid = new VertexGrid(parentPoints);
        var pairs = new List<(float Distance, Vector3 Middle)>();
        var gap = float.MaxValue;
        // parts that touch: only the points near the parent are looked up, and only nearby
        var near = MathF.Min(maxGap, NearMm) + ContactBandMm;
        foreach (var (index, box) in order)
        {
            if (box > near)
            {
                break;
            }
            if (grid.Nearest(childPoints[index], near) is var found and >= 0)
            {
                var distance = Vector3.Distance(parentPoints[found], childPoints[index]);
                pairs.Add((distance, (parentPoints[found] + childPoints[index]) / 2));
                gap = MathF.Min(gap, distance);
            }
        }
        if (pairs.Count == 0 && maxGap > NearMm)
        {
            // apart: a thinned-out search is close enough for where the socket goes
            var step = Math.Max(1, order.Count / 2000);
            for (var k = 0; k < order.Count; k += step)
            {
                var (index, box) = order[k];
                if (box > gap + ContactBandMm || box > maxGap + ContactBandMm)
                {
                    break;
                }
                var nearest = grid.Nearest(childPoints[index]);
                if (nearest < 0)
                {
                    continue;
                }
                var other = parentPoints[nearest];
                var distance = Vector3.Distance(other, childPoints[index]);
                pairs.Add((distance, (other + childPoints[index]) / 2));
                gap = MathF.Min(gap, distance);
            }
        }
        if (gap > maxGap)
        {
            return null;
        }
        var sum = Vector3.Zero;
        var count = 0;
        foreach (var (distance, middle) in pairs)
        {
            if (distance <= gap + ContactBandMm)
            {
                sum += middle;
                count++;
            }
        }
        if (count == 0)
        {
            return null; // only non-finite points: no place to name
        }
        return (sum / count, gap);
    }

    /// <summary>
    /// The part a placed part rests on: of <paramref name="others"/> (mesh and build-space transform),
    /// the one it comes closest to, if that is within <see cref="TouchingGapMm"/>; -1 when it touches none.
    /// The <paramref name="preferred"/> one (its parent in the part list) wins whenever it rests on it
    /// too, however close another part comes.
    /// </summary>
    public static int Touching(MeshData mesh, Matrix4x4 world, IReadOnlyList<(MeshData Mesh, Matrix4x4 World)> others, int preferred = -1)
    {
        var points = Surface(mesh, world, ChildPoints);
        if (preferred >= 0 && preferred < others.Count
            && Contact(points, Surface(others[preferred].Mesh, others[preferred].World, ParentPoints), TouchingGapMm) is not null)
        {
            return preferred;
        }
        var best = -1;
        var bestGap = TouchingGapMm;
        for (var i = 0; i < others.Count; i++)
        {
            if (i != preferred && Contact(points, Surface(others[i].Mesh, others[i].World, ParentPoints), bestGap) is { } contact && contact.Gap <= bestGap)
            {
                best = i;
                bestGap = contact.Gap;
            }
        }
        return best;
    }

    // ---------- storage ----------

    /// <summary>
    /// Whether a part's saved sockets were set up by the user (saved with the Save button, or from a
    /// unit file). A row that holds only learned joints was not: those parts keep using
    /// <see cref="SocketFinder"/>'s proposals, with the joints added (<see cref="WithJoints"/>).
    /// Known limit: the row does not record who saved it, so a list the user saved holding only
    /// learned joints (they deleted every other socket and saved), or a "no sockets" list that later
    /// got a joint, reads as not set up and the part gets proposals again.
    /// </summary>
    public static bool IsSetUp(IReadOnlyList<Socket>? saved) => saved is not null && (saved.Count == 0 || saved.Any(s => !IsJoint(s)));

    /// <summary>
    /// <paramref name="sockets"/> plus the learned joints of <paramref name="from"/> that it lacks (by
    /// label): proposals plus the part's joints, or a unit file's sockets plus the joints taught here.
    /// </summary>
    public static List<Socket> WithJoints(IEnumerable<Socket> sockets, IEnumerable<Socket>? from)
    {
        var list = sockets.ToList();
        foreach (var joint in from?.Where(IsJoint) ?? Enumerable.Empty<Socket>())
        {
            if (!list.Any(s => s.Label == joint.Label))
            {
                list.Add(joint);
            }
        }
        return list;
    }

    /// <summary>
    /// What to save for a part after learning a joint: its saved sockets (none, if it was never set
    /// up) with the joint added, replacing an older socket with the same label. Saving this keeps a
    /// set-up part set up, and a part that only had proposals still gets proposals.
    /// </summary>
    public static List<Socket> Remember(IReadOnlyList<Socket>? saved, Socket joint) =>
        (saved ?? Array.Empty<Socket>()).Where(s => s.Label != joint.Label).Append(joint).ToList();

    /// <summary>A part's sockets without the halves of the joints with these ids.</summary>
    public static List<Socket> Forget(IEnumerable<Socket> sockets, IReadOnlySet<string> ids) =>
        sockets.Where(s => IdOf(s) is not { } id || !ids.Contains(id)).ToList();

    // ---------- building ----------

    /// <summary>
    /// Where a part just added to the build goes by a learned joint: hanging from a part it was
    /// taught on (whose half is free), or, when the build's root was taught onto it, under it as the
    /// new root's child (the new part takes the root's place, the build stays where it is). Null when
    /// no learned joint fits.
    /// </summary>
    public static JointChoice? Choose(Build build, BuildNode node, Func<BuildNode, IReadOnlyList<Socket>?> socketsOf)
    {
        if (socketsOf(node) is not { } own || !own.Any(IsJoint))
        {
            return null;
        }
        foreach (var mine in own.Where(IsChildHalf))
        {
            var wanted = ParentLabel(IdOf(mine)!);
            foreach (var candidate in build.Nodes.Where(n => n != node && !AutoSnap.IsBelow(build, n, node)))
            {
                if (socketsOf(candidate)?.FirstOrDefault(s => s.Label == wanted) is { } parentSocket && !AutoSnap.Taken(build, candidate, parentSocket))
                {
                    return new JointChoice(candidate, parentSocket, node, mine);
                }
            }
        }
        if (build.Root is { } root && root != node && node.ParentId == root.Id)
        {
            foreach (var mine in own.Where(IsParentHalf))
            {
                if (socketsOf(root)?.FirstOrDefault(s => s.Label == ChildLabel(IdOf(mine)!)) is { } rootSocket && !AutoSnap.Taken(build, node, mine))
                {
                    return new JointChoice(node, mine, root, rootSocket);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Parts already in the build that were taught onto <paramref name="node"/> and wait beside the
    /// build (<paramref name="setAside"/>: put there because nothing fitted when they were added),
    /// each with the joint that hangs it on the node. One per free half of the node. Parts the user
    /// placed by hand are left alone.
    /// </summary>
    public static List<JointChoice> FreeChildren(Build build, BuildNode node, Func<BuildNode, IReadOnlyList<Socket>?> socketsOf, Func<BuildNode, bool> setAside)
    {
        var found = new List<JointChoice>();
        if (socketsOf(node) is not { } own)
        {
            return found;
        }
        foreach (var mine in own.Where(IsParentHalf).Where(s => !AutoSnap.Taken(build, node, s)))
        {
            var wanted = ChildLabel(IdOf(mine)!);
            foreach (var candidate in build.Nodes.Where(n => n != node && n != build.Root && n.Attachment is null && setAside(n) && !AutoSnap.IsBelow(build, node, n)
                && !found.Any(f => f.Child == n)))
            {
                if (socketsOf(candidate)?.FirstOrDefault(s => s.Label == wanted) is { } childSocket)
                {
                    found.Add(new JointChoice(node, mine, candidate, childSocket));
                    break;
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Puts a learned joint together: the child goes exactly where it was taught on the parent and
    /// records the joint. When the child is an ancestor of the parent (the build's root taught onto
    /// a part just added under it), the parent first takes the child's place in the tree and is put
    /// where the child keeps its own place.
    /// </summary>
    public static void Apply(Build build, JointChoice choice)
    {
        if (AutoSnap.IsBelow(build, choice.Parent, choice.Child))
        {
            if (choice.Parent.ParentId != choice.Child.Id)
            {
                throw new InvalidOperationException("only a part hanging straight from the other can take its place");
            }
            var relative = Mating.ChildTransform(choice.ParentSocket, choice.ChildSocket);
            Matrix4x4.Invert(relative, out var inverse);
            var parentWorld = inverse * build.WorldTransform(choice.Child);
            choice.Parent.ParentId = choice.Child.ParentId;
            build.SetWorldTransform(choice.Parent, parentWorld);
        }
        build.Attach(choice.Child, choice.Parent, choice.ParentSocket, choice.ChildSocket);
    }

    /// <summary>
    /// About <paramref name="max"/> points on a part's surface in build space: its vertices
    /// (<see cref="KitFitter.Sample"/>) and points across big triangles, which have surface far from
    /// any vertex (a vehicle's flat panel is two triangles).
    /// </summary>
    private static Vector3[] Surface(MeshData mesh, Matrix4x4 world, int max)
    {
        var points = new List<Vector3>(KitFitter.Sample(mesh, world, max));
        var area = 0.0;
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var a = mesh.Vertices[mesh.Indices[t * 3]];
            area += Vector3.Cross(mesh.Vertices[mesh.Indices[t * 3 + 1]] - a, mesh.Vertices[mesh.Indices[t * 3 + 2]] - a).Length() / 2;
        }
        if (!(area > 0))
        {
            return points.ToArray();
        }
        var spacing = MathF.Max((float)Math.Sqrt(area / max), 0.2f);
        for (var t = 0; t < mesh.TriangleCount && points.Count < 4 * max; t++)
        {
            var a = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3]], world);
            var b = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3 + 1]], world);
            var c = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3 + 2]], world);
            var longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            if (!(longest > 2 * spacing))
            {
                continue;
            }
            var n = Math.Min((int)MathF.Ceiling(longest / spacing), 200);
            for (var i = 0; i <= n; i++)
            {
                for (var j = 0; j <= n - i; j++)
                {
                    points.Add(a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n));
                }
            }
        }
        return points.ToArray();
    }

    /// <summary>
    /// Swaps the part of a node that hangs by a learned joint. If the new part was taught onto the
    /// same parent part, it takes that joint's place (keeping the node's turn, as any swap does);
    /// otherwise it keeps the old part's place without a joint, so a swap never mates two
    /// unrelated Custom sockets. Returns whether it hangs by a learned joint again.
    /// </summary>
    public static bool Swap(Build build, BuildNode node, string partKey, string filePath, string name, IReadOnlyList<Socket>? parentSockets, IReadOnlyList<Socket> newSockets, int? body = null)
    {
        if (node.ParentId is not { } parentId || build.Find(parentId) is not { } parent)
        {
            throw new InvalidOperationException("the part hangs from nothing");
        }
        var id = IdOf(parent.PartKey, partKey);
        var parentSocket = parentSockets?.FirstOrDefault(s => s.Label == ParentLabel(id));
        var childSocket = newSockets.FirstOrDefault(s => s.Label == ChildLabel(id));
        if (node.Attachment is { Loose: false } && parentSocket is not null && childSocket is not null)
        {
            build.Swap(node, partKey, filePath, name, parentSocket, childSocket, body);
            // Build.Swap keeps the parent's socket; a learned joint of another pair has its own
            node.Attachment = node.Attachment! with { ParentKind = parentSocket.Kind, ParentLabel = parentSocket.Label };
            return true;
        }
        build.Swap(node, partKey, filePath, name, body: body);
        build.MoveUnder(node, parent);
        return false;
    }

    private static bool IsFinite(Matrix4x4 m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14)
        && float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24)
        && float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34)
        && float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);

    private static Vector3 Middle(Vector3[] points)
    {
        if (points.Length == 0)
        {
            return Vector3.Zero;
        }
        var sum = Vector3.Zero;
        foreach (var p in points)
        {
            sum += p;
        }
        return sum / points.Length;
    }
}
