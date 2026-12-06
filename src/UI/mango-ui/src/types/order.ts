export interface OrderDto {
    id: string;
    orderTime: string;
    orderTotal: number;
    status: string;
    itemCount: number;
}

export interface OrderDetailDto {
    id: string;
    orderTime: string;
    pickupDate: string;
    orderTotal: number;
    discountTotal: number;
    status: string;
    paymentStatus: boolean;
    firstName: string;
    lastName: string;
    email: string;
    phone?: string;
    couponCode?: string;
    cancelReason?: string;
    items: OrderItemDto[];
}

export interface OrderItemDto {
    id: string;
    productId: string;
    /** Null on a line stored without product details (before BUG-ORDER-001); its price is then 0 and unknown. */
    productName: string | null;
    /** The unit price at checkout. */
    price: number;
    count: number;
}
