namespace CaelithasEngine.Rendering.Devices;

// What a shader is handed that holds device addresses: push constants, or a row of a buffer. Every new one takes part, so that no address is ever 0
// (GpuDevice.CheckAddresses).
internal interface IAddressRecord
{
    // The name of the first of its addresses that is 0, or null if none is.
    string? NullAddress { get; }
}
