namespace AuxPulse.Core;

public sealed record ChatEvent(int ChatKind, string Sender, string Message, bool FromSelf);

public sealed record EmoteEvent(int EmoteId, string Instigator, string Target, bool InstigatorIsSelf, bool TargetIsSelf);

public sealed record SlappyAction(long Seq, string Kind, string Phase, string Actor, string Target, bool ActorIsSelf, bool TargetIsSelf);
