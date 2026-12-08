namespace CppSpy.Core.Assets;

public static class VorbisDecoder
{
    public static Result<VorbisPcm> Decode(byte[] identificationHeader, byte[] setupHeader, IReadOnlyList<byte[]> audioPackets)
    {
        var identification = VorbisIdentification.Parse(identificationHeader);
        if (!identification.IsOk) return Result<VorbisPcm>.Fail(identification.Error!);
        var setup = VorbisSetup.Parse(setupHeader, identification.Value!.Channels);
        if (!setup.IsOk) return Result<VorbisPcm>.Fail(setup.Error!);
        try
        {
            var stream = new VorbisStreamDecoder(identification.Value!, setup.Value!);
            foreach (byte[] packet in audioPackets) stream.DecodePacket(packet);
            return Result<VorbisPcm>.Ok(stream.Finish());
        }
        catch (Exception exception) when (exception is VorbisFormatException or IndexOutOfRangeException or ArgumentException)
        {
            return Result<VorbisPcm>.Fail(exception is VorbisFormatException ? exception.Message : "vorbis packet is corrupt");
        }
    }
}
