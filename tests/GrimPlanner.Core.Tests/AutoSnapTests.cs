using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Tests;

public sealed class AutoSnapTests
{
    private static Socket S(SocketKind kind, float x = 0, float y = 0, float z = 0, string? label = null) =>
        new Socket(kind, new Vector3(x, y, z), Vector3.UnitZ, -Vector3.UnitY, label).Normalized();

    private sealed class Kit
    {
        public readonly Build Build = new();
        public readonly Dictionary<BuildNode, IReadOnlyList<Socket>> Sockets = new();

        public BuildNode Add(string name, params Socket[] sockets)
        {
            var node = Build.Add("key:" + name, name + ".stl", name, Build.Root);
            Sockets[node] = sockets;
            return node;
        }

        public SnapChoice? Choose(BuildNode node, PartType type) => AutoSnap.Choose(Build, node, type, n => Sockets.GetValueOrDefault(n));
    }

    [Fact]
    public void An_arm_hangs_from_a_shoulder_never_from_its_wrist()
    {
        // CaptainFinal: the body offers only a left shoulder; the power fist took it and offers its wrist
        var kit = new Kit();
        var body = kit.Add("body", S(SocketKind.ShoulderLeft), S(SocketKind.Neck));
        var fist = kit.Add("power fist", S(SocketKind.ShoulderLeft), S(SocketKind.Hand));
        kit.Build.Attach(fist, body, kit.Sockets[body][0], kit.Sockets[fist][0]);
        var rightArm = kit.Add("right arm down", S(SocketKind.ShoulderRight), S(SocketKind.Hand));

        Assert.Null(kit.Choose(rightArm, PartType.Arm));
    }

    [Fact]
    public void A_separate_hand_hangs_from_a_wrist_and_a_weapon_goes_into_its_grip()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.ShoulderLeft), S(SocketKind.Hand, z: -5));
        var hand = kit.Add("hand grip", S(SocketKind.Hand), S(SocketKind.Grip, z: 3));

        var handChoice = kit.Choose(hand, PartType.Arm);
        Assert.NotNull(handChoice);
        Assert.Equal(arm, handChoice!.Parent);
        Assert.Equal(SocketKind.Hand, handChoice.ParentSocket.Kind);
        kit.Build.Attach(hand, arm, handChoice.ParentSocket, handChoice.Own);

        var sword = kit.Add("chainsword", S(SocketKind.Hand));
        var swordChoice = kit.Choose(sword, PartType.Weapon);
        Assert.NotNull(swordChoice);
        Assert.Equal(hand, swordChoice!.Parent);
        Assert.Equal(SocketKind.Grip, swordChoice.ParentSocket.Kind);
    }

    [Fact]
    public void A_weapon_takes_a_bare_wrist_when_no_hand_has_a_grip()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.ShoulderRight), S(SocketKind.Hand));
        var pistol = kit.Add("plasma pistol", S(SocketKind.Hand));

        var choice = kit.Choose(pistol, PartType.Weapon);

        Assert.Equal(arm, choice!.Parent);
        Assert.Equal(SocketKind.Hand, choice.ParentSocket.Kind);
    }

    [Fact]
    public void Pauldrons_and_bases_never_snap_and_heads_only_to_necks()
    {
        var kit = new Kit();
        kit.Add("body", S(SocketKind.Neck), S(SocketKind.Back), S(SocketKind.Base));
        var pad = kit.Add("pad", S(SocketKind.Back));
        var baseNode = kit.Add("base", S(SocketKind.Base));
        var head = kit.Add("helmet", S(SocketKind.Neck), S(SocketKind.Back));

        Assert.Null(kit.Choose(pad, PartType.Pauldron));
        Assert.Null(kit.Choose(baseNode, PartType.Base));
        Assert.Equal(SocketKind.Neck, kit.Choose(head, PartType.Head)!.Own.Kind);
    }

    [Fact]
    public void A_joint_with_an_estimated_socket_is_loose_and_only_moves_the_part()
    {
        var kit = new Kit();
        var legs = kit.Add("legs", S(SocketKind.Waist, 2.6f, -2.6f, 24.7f));
        var torso = kit.Add("torso", S(SocketKind.Waist, -0.3f, -2.1f, 30.6f, SocketFinder.EstimatedLabel));

        var choice = kit.Choose(torso, PartType.Body)!;
        var moved = AutoSnap.LooseTransform(Matrix4x4.Identity, choice.Own, choice.ParentSocket);

        Assert.True(choice.Loose);
        Assert.Equal(legs, choice.Parent);
        // only a move: the torso's estimated bottom lands on the legs' waist, not a turn
        Assert.Equal(Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitZ, moved));
        var landed = Vector3.Transform(choice.Own.Position, moved);
        Assert.Equal(2.6f, landed.X, 3);
        Assert.Equal(24.7f, landed.Z, 3);
    }

    [Fact]
    public void A_part_already_touching_its_kit_counts_as_in_place()
    {
        var body = new PartBounds("body", new Vector3(-43, -176, 0), new Vector3(-5, -134, 35));
        var helm = new PartBounds("helm", new Vector3(-15, -164, 29), new Vector3(-7, -157, 37));
        var far = new PartBounds("pistol", new Vector3(100, 0, 0), new Vector3(110, 8, 16));

        Assert.True(AutoSnap.AlreadyInPlace(helm, new[] { body }));
        Assert.False(AutoSnap.AlreadyInPlace(far, new[] { body }));
        Assert.False(AutoSnap.AlreadyInPlace(helm, Array.Empty<PartBounds>()));
    }

    [Fact]
    public void Only_a_loadout_in_assembled_pose_keeps_parts_in_place()
    {
        // Primaris Builder "Arms": every arm centred on the origin, laid out for printing
        var arms = new[]
        {
            new PartBounds("Arm_nohandA_L", new Vector3(-3.7f, -3.9f, 1.8f), new Vector3(3.7f, 3.9f, 15.7f)),
            new PartBounds("Arm_nohandA_R", new Vector3(-3.7f, -3.9f, 1.8f), new Vector3(3.7f, 3.9f, 15.7f)),
            new PartBounds("Arm_readyA_R", new Vector3(-6.1f, -7.2f, 1.2f), new Vector3(6.1f, 7.2f, 10.1f)),
        };
        // the Malum Caedo "Boltgun" loadout: in place but for the left arm and chainsword
        var malum = new[]
        {
            new PartBounds("body", new Vector3(-23, -18, 0), new Vector3(0, 10, 35)),
            new PartBounds("helm", new Vector3(-9, -10, 30), new Vector3(-2, -1, 39)),
            new PartBounds("pack", new Vector3(-16, 0, 24), new Vector3(3, 8, 40)),
            new PartBounds("pad", new Vector3(-1, -7, 24), new Vector3(7, 4, 34)),
            new PartBounds("arm", new Vector3(11, -6, 19), new Vector3(19, 2, 32)),
        };

        Assert.False(AutoSnap.LoadoutIsAssembled(arms));
        Assert.True(AutoSnap.LoadoutIsAssembled(malum));
        Assert.False(AutoSnap.LoadoutIsAssembled(malum.Take(1).ToList()));
    }

    [Fact]
    public void A_hand_fits_a_grip_but_not_the_other_way()
    {
        Assert.True(AutoSnap.Fits(SocketKind.Hand, SocketKind.Grip, PartType.Weapon));
        Assert.True(AutoSnap.Fits(SocketKind.Hand, SocketKind.Grip, PartType.Shield));
        Assert.False(AutoSnap.Fits(SocketKind.Hand, SocketKind.Grip, PartType.Arm)); // a hand never goes into another hand's grip
        Assert.True(AutoSnap.Fits(SocketKind.Neck, SocketKind.Neck));
        Assert.False(AutoSnap.Fits(SocketKind.Grip, SocketKind.Hand));
        Assert.False(AutoSnap.Fits(SocketKind.Grip, SocketKind.Grip));
        Assert.False(AutoSnap.Fits(SocketKind.Back, SocketKind.Neck));
    }

    [Fact]
    public void A_loose_joint_is_recorded_so_its_socket_is_taken_and_kept_by_a_save()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.ShoulderLeft), S(SocketKind.Hand, z: -5, label: SocketFinder.EstimatedLabel));
        var grip = kit.Add("hand grip", S(SocketKind.Hand), S(SocketKind.Grip));
        var choice = kit.Choose(grip, PartType.Arm)!;
        Assert.True(choice.Loose);
        var seated = Matrix4x4.CreateTranslation(0, 0, -6.5f);

        kit.Build.AttachLoose(grip, arm, choice.ParentSocket, choice.Own, seated);

        Assert.Equal(arm.Id, grip.ParentId);
        Assert.True(grip.Attachment!.Loose);
        Assert.Equal(seated, kit.Build.WorldTransform(grip));
        // a second hand finds the wrist taken
        var pistolHand = kit.Add("bolt pistol hand", S(SocketKind.Hand));
        Assert.Null(kit.Choose(pistolHand, PartType.Arm));
        // the flag survives a save; old files without it read as a normal joint
        var copy = KitbashJson.Read<Build>(KitbashJson.Write(kit.Build));
        Assert.True(copy.Find(grip.Id)!.Attachment!.Loose);
        var old = KitbashJson.Read<SocketRef>("""{"parentKind":"neck","parentLabel":null,"childKind":"neck","childLabel":null,"rollRadians":0}""");
        Assert.False(old.Loose);
    }

    [Fact]
    public void Swapping_a_loosely_joined_part_unsnaps_it()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.Hand, label: SocketFinder.EstimatedLabel));
        var grip = kit.Add("hand grip", S(SocketKind.Hand));
        kit.Build.AttachLoose(grip, arm, kit.Sockets[arm][0], kit.Sockets[grip][0], Matrix4x4.CreateTranslation(1, 2, 3));

        kit.Build.Swap(grip, "key:fist", "fist.stl", "fist", kit.Sockets[arm][0], S(SocketKind.Hand));

        Assert.Null(grip.Attachment);
        Assert.Equal(Matrix4x4.CreateTranslation(1, 2, 3), kit.Build.WorldTransform(grip));
    }

    [Fact]
    public void An_arm_without_a_shoulder_face_hangs_nowhere_rather_than_by_its_wrist()
    {
        // Primaris "Arm readyA R": no flat shoulder face, only an estimated wrist
        var kit = new Kit();
        var torso = kit.Add("torso", S(SocketKind.ShoulderLeft), S(SocketKind.ShoulderRight));
        var left = kit.Add("Arm nohandA L", S(SocketKind.ShoulderLeft), S(SocketKind.Hand, z: -10, label: SocketFinder.EstimatedLabel));
        kit.Build.Attach(left, torso, kit.Sockets[torso][0], kit.Sockets[left][0]);
        var ready = kit.Add("Arm readyA R", S(SocketKind.Hand, label: SocketFinder.EstimatedLabel));

        Assert.Null(kit.Choose(ready, PartType.Arm));
        Assert.False(AutoSnap.IsSeparateHand(kit.Sockets[ready]));
        Assert.True(AutoSnap.IsSeparateHand(new[] { S(SocketKind.Hand) })); // a fist: a found wrist, no grip
        Assert.True(AutoSnap.IsSeparateHand(new[] { S(SocketKind.Hand), S(SocketKind.Grip) }));
        Assert.True(AutoSnap.IsSeparateHand(new[] { S(SocketKind.Hand, label: SocketFinder.EstimatedLabel), S(SocketKind.Grip) }));
    }

    [Fact]
    public void Nothing_snaps_onto_a_part_set_aside()
    {
        var kit = new Kit();
        kit.Add("torso", S(SocketKind.Neck));
        var aside = kit.Add("Arm readyA L", S(SocketKind.Hand, label: SocketFinder.EstimatedLabel));
        var rifle = kit.Add("bolt rifle", S(SocketKind.Hand));

        Assert.Equal(aside, kit.Choose(rifle, PartType.Weapon)!.Parent);
        Assert.Null(AutoSnap.Choose(kit.Build, rifle, PartType.Weapon, n => kit.Sockets.GetValueOrDefault(n), n => n == aside));
    }

    [Fact]
    public void A_weapon_typed_hand_never_goes_into_another_grip()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.ShoulderLeft), S(SocketKind.Hand, z: -5));
        var grip = kit.Add("hand grip", S(SocketKind.Hand), S(SocketKind.Grip));
        kit.Build.Attach(grip, arm, kit.Sockets[arm][1], kit.Sockets[grip][0]);
        var flamerHand = kit.Add("hand flamer hand", S(SocketKind.Hand), S(SocketKind.Grip));

        Assert.Null(kit.Choose(flamerHand, PartType.Weapon));
    }

    [Fact]
    public void An_arm_holding_a_shield_hangs_from_a_shoulder_not_from_another_wrist()
    {
        // Custodes "armL_1 _shield": typed Shield (the shield it holds), a found wrist, no shoulder face
        var kit = new Kit();
        var torso = kit.Add("torso fix", S(SocketKind.ShoulderRight), S(SocketKind.Neck));
        var swordArm = kit.Add("armR 1 sword", S(SocketKind.ShoulderRight), S(SocketKind.Hand));
        kit.Build.Attach(swordArm, torso, kit.Sockets[torso][0], kit.Sockets[swordArm][0]);
        var shieldArm = kit.Add("armL 1 shield", S(SocketKind.Hand));

        Assert.Null(kit.Choose(shieldArm, PartType.Shield));
        Assert.True(AutoSnap.IsNamedArm("armL 1 shield"));
        Assert.True(AutoSnap.IsNamedArm("left arm with knife"));
        Assert.False(AutoSnap.IsNamedArm("Hand_grip"));
        Assert.False(AutoSnap.IsNamedArm("armour plate"));
    }

    [Fact]
    public void A_fist_without_a_grip_still_hangs_from_a_wrist()
    {
        var kit = new Kit();
        var arm = kit.Add("arm", S(SocketKind.ShoulderLeft), S(SocketKind.Hand, z: -5));
        var fist = kit.Add("fist", S(SocketKind.Hand));

        Assert.Equal(arm, kit.Choose(fist, PartType.Arm)!.Parent);
    }

    [Fact]
    public void A_torso_or_head_is_seated_straight_down_even_on_slanted_hips()
    {
        // Legs_2A: the waist cut leans 28 degrees towards +X
        var slanted = new Socket(SocketKind.Waist, new Vector3(-2.5f, -1.1f, 24.4f), Vector3.Normalize(new Vector3(0.48f, 0, 0.88f)), -Vector3.UnitY);
        Assert.Equal(-Vector3.UnitZ, AutoSnap.SeatDirection(slanted));
        Assert.Equal(-Vector3.UnitZ, AutoSnap.SeatDirection(slanted with { Kind = SocketKind.Neck }));
        // legs added under a torso: the torso's waist looks down, so they rise into it
        var bodyWaist = new Socket(SocketKind.Waist, new Vector3(0, 0, 25), -Vector3.UnitZ, -Vector3.UnitY);
        Assert.Equal(Vector3.UnitZ, AutoSnap.SeatDirection(bodyWaist));
        // other joints along the socket: a hand into a wrist that points forward
        var wrist = new Socket(SocketKind.Hand, Vector3.Zero, -Vector3.UnitY, Vector3.UnitZ);
        Assert.Equal(Vector3.UnitY, AutoSnap.SeatDirection(wrist));
    }
}
