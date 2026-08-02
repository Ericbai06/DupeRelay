using System;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public interface IAuthorityPlanReservationHandle { }

    public interface IAuthorityPlanReservationResult
    {
        IAuthorityPlanReservationHandle Reservation { get; }
    }

    public interface IAuthorityPlanReservationCollector
    {
        TResult ReserveAndRegister<TResult>(Func<TResult> reserve)
            where TResult : IAuthorityPlanReservationResult;
    }

    internal interface IAuthorityPlanReservationControl : IAuthorityPlanReservationHandle
    {
        void AbortBeforePublication();
        void CommitAfterJournalAppend();
        void PoisonAfterPublicationFailure();
    }
}
