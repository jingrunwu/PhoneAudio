namespace Linked;

/// <summary>
/// Machine-readable reason the receiver could not start, keep running, or be scanned.
/// <see cref="ReceiverFailure.Detail"/> carries raw diagnostics only; user-facing copy is
/// owned by the receiver-status module.
/// </summary>
public enum ReceiverFailureKind
{
    ScanFailed,
    ConnectionCreateFailed,
    SinkEnableFailed,
    StateReadFailed,
    Disconnected,
    OpenTimeout,
    OpenFailedStatus,
    OpenFailedException,
    InternalError
}

public sealed record ReceiverFailure(ReceiverFailureKind Kind, string Detail);
