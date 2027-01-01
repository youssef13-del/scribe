using NAudio.CoreAudioApi.Interfaces;
namespace Scribe;

public static partial class Audio
{
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct ActivationBlob
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Size;
        [FieldOffset(16)] public nint Data;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IOperation
    {
        void GetActivateResult(out int status, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompletion
    {
        [PreserveSig] int ActivateCompleted(IOperation operation);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Completion : ICompletion
    {
        internal readonly TaskCompletionSource<object> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActivateCompleted(IOperation operation)
        {
            try
            {
                operation.GetActivateResult(out int status, out object result);
                Marshal.ThrowExceptionForHR(status);
                Ready.TrySetResult(result);
            }
            catch (Exception e) { Ready.TrySetException(e); }
            return 0;
        }
    }

    [DllImport("Mmdevapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true, PreserveSig=false)]
    static extern void ActivateAudioInterfaceAsync(string path, in Guid iid, in ActivationBlob parameters,
        ICompletion handler, out IOperation operation);

    static unsafe IAudioClient ProcessClient(int pid)
    {
        // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK, PID, INCLUDE_TARGET_PROCESS_TREE
        int* args = stackalloc int[] { 1, pid, 0 };
        var blob = new ActivationBlob { Type = 65, Size = 12, Data = (nint)args };
        var handler = new Completion();
        ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", typeof(IAudioClient).GUID, blob, handler, out var operation);
        try { return (IAudioClient)handler.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); }
        finally { Release(operation); GC.KeepAlive(handler); }
    }
}
