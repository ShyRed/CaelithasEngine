namespace CaelithasEngine.Rendering.Devices;

// What a shader is handed that holds device addresses: push constants, or a row of a buffer. Every new one takes part, so that no address is ever null and
// nothing that a shader writes lies in the zeros that all share (GpuDevice.CheckAddresses).
internal interface IAddressRecord
{
    // The name of the first of its addresses that is wrong, or null if none is: a null address (GpuDevice.IsNull), or for one that a shader writes the zeros'.
    string? WrongAddress(ulong zeros);
}
