namespace Allegiance.Core.Wire;

/// <summary>
/// <c>FM_S_EXPORT</c> (id 26) for <c>OT_mine</c> (3) — the mine half of the
/// generic object-export message, mirroring <see cref="ExportStation"/>
/// (OT_station), <see cref="ExportShip"/> (OT_ship), <see cref="ExportCluster"/>
/// (OT_cluster) and <see cref="ExportWarp"/> (OT_warp). Unlike missiles, mines
/// need no dedicated "instance" message (<c>PROJECTILE_INSTANCE</c> 12 /
/// <c>FIRE_MISSILE</c> 70): the reference server creates a mine through the
/// <b>same generic</b> <c>CreateObject(..., OT_mine, &amp;obj, sizeof(obj))</c>
/// path every other exported object uses (<c>FedSrv.CPP:10072</c>), and the
/// native client exports one via <c>CmineIGC::Export</c>
/// (<c>src/Igc/mineigc.cpp:158-181</c>) writing <c>sizeof(DataMineExport)</c>.
/// So this task is a new <c>ExportMine</c> codec sharing fmid 26 — not a new
/// fmid and not a var-item-array message like <c>FireMissile</c>'s.
/// <code>
///   offset 0: ushort cbmsg
///   offset 2: ushort fmid = 26
///   offset 4: VarItem (ib, cb) for exportData
///   offset 8: int32   objecttype   (4-byte; [v1_enum] AGCObjectType) = OT_mine (3)
///   offset 12: exportData blob = DataMineExport (32 B fixed)
///   = 44 B message, no further blobs.
/// </code>
/// <c>objecttype</c> is the same <c>[v1_enum]</c> <c>AGCObjectType</c> 4-byte
/// int32 as the other EXPORT codecs; <c>OT_mine</c> = <c>AGC_Mine</c> = 3
/// (<c>src/Igc/igc.h:122</c>). The blob is the fixed 32-byte
/// <see cref="DataMineExport"/> (§OT_mine, <c>DataMineExport.cs</c>). The
/// enclosing var-item is the EXPORT envelope's own mechanism, not evidence the
/// blob varies in length — <c>DataMineExport</c> is fixed at 32 bytes and
/// <c>Decode</c> requires exactly that.
/// </summary>
public sealed class ExportMine : IFedMessage
{
    public const ushort Fmid = 26;

    /// <summary><c>OT_mine</c> = <c>AGC_Mine</c> = 3 (<c>src/Igc/igc.h:122</c>) — the only object type this codec emits.</summary>
    public const int OtMine = 3;

    /// <summary>Wire width of the fixed <see cref="DataMineExport"/> payload.</summary>
    public const int DataMineSize = DataMineExport.Size;   // 32

    /// <summary>Wire width of the whole message: header(4) + var item(4) + objecttype(4) + DataMineExport(32).</summary>
    public const int FixedSize = 12 + DataMineSize;        // 44

    public int ObjectType = OtMine;         // int32 (not short) — [v1_enum] AGCObjectType
    public DataMineExport Mine;             // the OT_mine record

    public ushort GetFmid() => Fmid;

    /// <summary>
    /// Build the fresh-creation export for a <see cref="Sim.Mine"/>, the
    /// analogue of <c>ServerShipUpdate.FromModel</c> — a public Core factory so
    /// the <see cref="Allegiance.Server.Server"/> broadcast (which lacks access
    /// to the internal <see cref="CompactQuant"/>) can encode the fraction via
    /// the established div-240 <see cref="CompactQuant.Percent"/> convention.
    /// Fields mirror <c>CmineIGC::Export</c> (<c>src/Igc/mineigc.cpp:158-185</c>):
    /// <c>p0</c> = the mine's position, <c>mineID</c> = the mine's id,
    /// <c>exportF</c> = true,
    /// <c>clusterID</c> = its sector, <c>minetypeID</c> = its decoded type's
    /// <c>ExpendableTypeId</c>, <c>launcherID</c> =
    /// <paramref name="launcherId"/> (the real laying ship's id — <c>NA</c> if
    /// none, mirroring <c>pdme-&gt;launcherID = m_launcher ?
    /// m_launcher-&gt;GetObjectID() : NA</c>, <c>mineigc.cpp:175</c>),
    /// <c>sideID</c> = <paramref name="sideId"/>, <c>fraction</c> = 240
    /// (<c>Percent(mine.Fraction)</c>; a freshly-armed mine is 1.0f,
    /// <c>mineigc.cpp:88</c>).
    /// <para><c>time0</c> = <see cref="Sim.Mine.CreationTimeMilliseconds"/>,
    /// the mine's <c>m_time0</c> in server simulation milliseconds — native
    /// <c>pdme-&gt;time0 = m_time0</c> (<c>src/Igc/mineigc.cpp:167</c>), read
    /// back by a receiver through <c>ClientTimeFromServerTime</c>
    /// (<c>mineigc.cpp:44</c>). It is the lay instant, so a mine
    /// <b>discovered or joined later</b> carries the same value its first
    /// viewers got, and its on-screen lifetime fraction is the real age.</para>
    /// <para><c>createNow</c> = false: a mine the simulation lays mid-game has
    /// <c>m_bCreateNow == false</c> (<c>mineigc.cpp:23</c>; the live deploy
    /// paths never call <c>SetCreateNow</c>, <c>FedSrv.CPP:5725-5749</c>), so
    /// the receiver converts <c>time0</c> rather than stamping its own now. Only
    /// the SQL map-instance load sets it (<c>FedSrv.CPP:10072-10073</c>), a path
    /// this port does not have; every mine here has a real creation time.</para>
    /// </summary>
    public static ExportMine FromMine(Sim.Mine mine, short launcherId, short sideId)
    {
        var m = mine.MineType;
        return new ExportMine
        {
            ObjectType = OtMine,
            Mine = new DataMineExport(
                P0: mine.Position,
                Time0: mine.CreationTimeMilliseconds,
                MineId: mine.Id,
                ExportF: true,
                ClusterId: mine.OwnerSector.Id,
                MinetypeId: m.ExpendableTypeId,
                LauncherId: launcherId,
                SideId: sideId,
                Fraction: CompactQuant.Percent(mine.Fraction),
                CreateNow: false),
        };
    }


    public byte[] Encode()
    {
        var buf = new byte[FixedSize];
        WireWriter w = new(buf);
        w.WriteU16(0);              // cbmsg placeholder
        w.WriteU16(Fmid);

        int slotIb = w.Reserve(2);            // var-item ib
        int slotCb = w.Reserve(2);            // var-item cb

        w.WriteI32(ObjectType);               // objecttype — int32 at offset 8, 4-aligned, no pad

        // exportData blob (offset 12) = DataMineExport (32 B fixed).
        int blobStart = w.Position;
        w.WriteBytes(Mine.Encode());
        int blobEnd = w.Position;
        if (blobEnd - blobStart != DataMineSize)
            throw new InvalidOperationException($"EXPORT DataMineExport layout drift: {blobEnd - blobStart} != {DataMineSize}");

        w.WriteU16At(slotIb, (ushort)blobStart);
        w.WriteU16At(slotCb, (ushort)(blobEnd - blobStart));
        w.WriteU16At(0, (ushort)w.Position);
        if (w.Position != FixedSize) throw new InvalidOperationException($"EXPORT mine layout drift: {w.Position} != {FixedSize}");
        return buf;
    }

    public static ExportMine Decode(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < FixedSize)
            throw new ArgumentException($"EXPORT mine needs >= {FixedSize} bytes, got {buf.Length}");
        var hdr = FedMessageHeader.Read(buf);
        if (hdr.Fmid != Fmid) throw new ArgumentException($"expected EXPORT fmid={Fmid}, got {hdr.Fmid}");
        if (hdr.CbMsg != buf.Length) throw new ArgumentException($"cbmsg={hdr.CbMsg} != buffer length {buf.Length}");

        VarItem vi = VarItem.Read(buf.Slice(4));
        int objectType = BitConverter.ToInt32(buf.Slice(8));   // int32, offset 8
        if (objectType != OtMine)
            throw new ArgumentException($"objecttype={objectType} != OT_mine {OtMine} (this codec only emits mines)");
        if (vi.Cb != DataMineSize)
            throw new ArgumentException($"exportData cb={vi.Cb} != DataMineExport {DataMineSize}");

        var mine = DataMineExport.Decode(buf.Slice(vi.Ib, vi.Cb));

        return new ExportMine { ObjectType = objectType, Mine = mine };
    }
}
