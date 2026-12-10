import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useForm } from 'react-hook-form';
import { isAxiosError } from 'axios';
import { useAuth, useCart, useApi } from '@/hooks';
import { useTranslation } from 'react-i18next';
import { PageMetadata, TextBox } from '@/components';
import { ROUTES } from '@/constants';
import type { CheckoutRequest, CartDetails, ResultModel, UiMessage } from '@/types';
import './CheckoutPage.css';

interface CheckoutFormData {
    firstName: string;
    lastName: string;
    email: string;
    phone: string;
    pickupDate: string;
    cardNumber: string;
    cvv: string;
    expiryMonthYear: string;
}

/**
 * `yyyy-MM-ddTHH:mm` in the browser's time zone: what a datetime-local input shows and returns.
 * `toISOString()` alone gives UTC wall time, which the input would show as local time.
 */
function toDateTimeLocalValue(date: Date): string {
    return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
}

export function CheckoutPage() {
    const { user } = useAuth();
    const { cart, isLoading, refresh } = useCart();
    const { cart: cartService } = useApi();
    const navigate = useNavigate();
    const { t } = useTranslation();

    const [isSubmitting, setIsSubmitting] = useState(false);
    const [submitError, setSubmitError] = useState<UiMessage | null>(null);
    const [orderPlaced, setOrderPlaced] = useState(false);

    // The server charges the cart as it is now (prices, coupon, another tab), so show that one.
    // The cart already loaded stays on screen while this reloads it.
    useEffect(() => {
        refresh();
    }, [refresh]);

    const {
        register,
        handleSubmit,
        formState: { errors }
    } = useForm<CheckoutFormData>({
        defaultValues: {
            firstName: user?.profile.given_name || user?.profile.name?.split(' ')[0] || '',
            lastName: user?.profile.family_name || user?.profile.name?.split(' ').slice(1).join(' ') || '',
            email: user?.profile.email || '',
            phone: '',
            // A quarter of an hour past the 1-hour minimum, so the default still passes validation
            // once the rest of the form has been filled in.
            pickupDate: toDateTimeLocalValue(new Date(Date.now() + 4500000)),
            cardNumber: '',
            cvv: '',
            expiryMonthYear: '',
        }
    });

    // After an order the reloaded cart is empty; keep "cart empty" off screen until the
    // confirmation page replaces this one.
    if (orderPlaced || (isLoading && !cart)) {
        return <div className="page-loading">{t('common.loading')}</div>;
    }

    if (!cart || cart.cartDetails.length === 0) {
        return (
            <div className="checkout-page checkout-page--empty">
                <div className="empty-msg">
                    <h2>{t('cart.empty')}</h2>
                    <p>{t('checkout.emptyHint')}</p>
                    <button className="btn-primary" onClick={() => navigate(ROUTES.HOME)}>{t('common.backToProducts')}</button>
                </div>
            </div>
        );
    }

    const onSubmit = async (data: CheckoutFormData) => {
        setSubmitError(null);
        setIsSubmitting(true);

        try {
            const request: CheckoutRequest = {
                ...data,
                // The input holds local wall time without an offset; send the instant it means.
                pickupDate: new Date(data.pickupDate).toISOString(),
                couponCode: cart.cartHeader.couponCode || '',
                discountTotal: cart.cartHeader.discountTotal,
                orderTotal: cart.cartHeader.orderTotal,
                cartTotalItems: cart.cartDetails.length,
            };

            const result = await cartService.checkout(request);

            if (!result.isError) {
                // The server deleted the cart; reload it so the navbar and cart page stop showing it.
                setOrderPlaced(true);
                refresh();
                navigate(ROUTES.CONFIRMATION);
            } else {
                setSubmitError({ text: result.errorMessage, key: 'checkout.placeOrderFailed' });
            }
        } catch (err) {
            // A refused checkout (400) says why, e.g. a coupon that covers the whole order, is used
            // up or has expired; show that rather than a generic failure.
            const reason = isAxiosError<ResultModel<string>>(err) ? err.response?.data?.errorMessage : undefined;
            setSubmitError({ text: reason, key: 'checkout.placeOrderError' });
        } finally {
            setIsSubmitting(false);
        }
    };

    return (
        <div className="checkout-page">
            <PageMetadata
                title={t('meta.storeTitle', { page: t('checkout.title') })}
                description={t('meta.checkoutDescription')}
            />
            <h1 className="checkout-page__title">{t('checkout.title')}</h1>

            {submitError && <div className="checkout-error-alert">{submitError.text || t(submitError.key)}</div>}

            <form className="checkout-container" onSubmit={handleSubmit(onSubmit)}>
                <section className="checkout-form">
                    <div className="checkout-section">
                        <h3>{t('checkout.personalDetails')}</h3>
                        <div className="form-grid">
                            <TextBox
                                label={t('checkout.firstName')}
                                error={errors.firstName?.message}
                                {...register('firstName', { required: t('checkout.validation.required') })}
                            />
                            <TextBox
                                label={t('checkout.lastName')}
                                error={errors.lastName?.message}
                                {...register('lastName', { required: t('checkout.validation.required') })}
                            />
                            <TextBox
                                label={t('checkout.email')}
                                type="email"
                                error={errors.email?.message}
                                {...register('email', {
                                    required: t('checkout.validation.required'),
                                    pattern: {
                                        value: /^[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}$/i,
                                        message: t('checkout.validation.email')
                                    }
                                })}
                            />
                            <TextBox
                                label={t('checkout.phone')}
                                type="tel"
                                error={errors.phone?.message}
                                {...register('phone', {
                                    required: t('checkout.validation.required'),
                                    pattern: {
                                        value: /^\d{10,15}$/,
                                        message: t('checkout.validation.phone')
                                    }
                                })}
                            />
                        </div>
                    </div>

                    <div className="checkout-section">
                        <h3>{t('checkout.deliveryInfo')}</h3>
                        <TextBox
                            label={t('checkout.pickupTime')}
                            type="datetime-local"
                            error={errors.pickupDate?.message}
                            {...register('pickupDate', {
                                required: t('checkout.validation.required'),
                                validate: (value) => {
                                    const pickup = new Date(value);
                                    const minTime = new Date(Date.now() + 3500000); // ~1 hour buffer
                                    return pickup > minTime || t('checkout.validation.pickupTime');
                                }
                            })}
                        />
                    </div>

                    <div className="checkout-section">
                        <h3>{t('checkout.paymentDetails')}</h3>
                        <div className="form-grid">
                            <TextBox
                                label={t('checkout.cardNumber')}
                                placeholder={t('checkout.cardNumberPlaceholder')}
                                containerClassName="form-field--wide"
                                error={errors.cardNumber?.message}
                                {...register('cardNumber', {
                                    required: t('checkout.validation.required'),
                                    pattern: {
                                        value: /^\d{16}$/,
                                        message: t('checkout.validation.cardNumber')
                                    }
                                })}
                            />
                            <TextBox
                                label={t('checkout.cvv')}
                                placeholder={t('checkout.cvvPlaceholder')}
                                maxLength={4}
                                error={errors.cvv?.message}
                                {...register('cvv', {
                                    required: t('checkout.validation.required'),
                                    pattern: {
                                        value: /^\d{3,4}$/,
                                        message: t('checkout.validation.cvv')
                                    }
                                })}
                            />
                            <TextBox
                                label={t('checkout.expiry')}
                                placeholder={t('checkout.expiryPlaceholder')}
                                maxLength={4}
                                error={errors.expiryMonthYear?.message}
                                {...register('expiryMonthYear', {
                                    required: t('checkout.validation.required'),
                                    pattern: {
                                        value: /^(0[1-9]|1[0-2])\d{2}$/,
                                        message: t('checkout.validation.expiry')
                                    }
                                })}
                            />
                        </div>
                    </div>
                </section>

                <aside className="checkout-summary">
                    <div className="summary-card">
                        <h3>{t('checkout.orderSummary')}</h3>
                        <div className="summary-items">
                            {cart.cartDetails.map((item: CartDetails) => (
                                <div key={item.id} className="summary-item">
                                    <span className="summary-item__name">{item.product?.name}</span>
                                    <span className="summary-item__count">x{item.count}</span>
                                    <span className="summary-item__price">
                                        ${((item.product?.price || 0) * item.count).toFixed(2)}
                                    </span>
                                </div>
                            ))}
                        </div>

                        <div className="summary-totals">
                            <div className="summary-row summary-row--total">
                                <span className="text-danger">{t('cart.total')}</span>
                                <span className="text-danger">${cart.cartHeader.orderTotal.toFixed(2)}</span>
                            </div>
                            {cart.cartHeader.discountTotal > 0 && (
                                <div className="summary-row summary-row--discount">
                                    <span className="text-success">{t('cart.discount')}</span>
                                    <span className="text-success">-${cart.cartHeader.discountTotal.toFixed(2)}</span>
                                </div>
                            )}
                        </div>

                        <button
                            type="submit"
                            className="btn-primary checkout-submit-btn"
                            disabled={isSubmitting}
                        >
                            {isSubmitting ? t('common.loading') : t('checkout.placeOrder')}
                        </button>
                    </div>
                </aside>
            </form>
        </div>
    );
}
