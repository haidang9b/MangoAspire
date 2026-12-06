/** Mirrors `Mango.Orchestrators.Dtos.CheckoutHealthDto`. */
export interface CheckoutHealthDto {
    /** Steps reached, in saga order: checked out → order created → stock reserved → payment succeeded. */
    checkedOut: number;
    orderCreated: number;
    stockReserved: number;
    paymentSucceeded: number;
    /** Checkouts the saga has not finished yet. */
    inProgress: number;
    /** Where the failed checkouts stopped. */
    failedAtStockReservation: number;
    failedAtPayment: number;
    /** Failed before the saga recorded the failure step. */
    failedAtUnknownStep: number;
    /** Stuck waiting for a service, then compensated by the timeout sweeper. */
    failedByTimeout: number;
}
