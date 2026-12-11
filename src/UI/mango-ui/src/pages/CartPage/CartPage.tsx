import { useEffect } from 'react';
import { Link } from 'react-router-dom';
import { useCart, useToast } from '@/hooks';
import { useTranslation } from 'react-i18next';
import { PageMetadata } from '@/components/PageMetadata';
import { ROUTES } from '@/constants';
import type { CartDetails } from '@/types';
import './CartPage.css';

export function CartPage() {
    const { cart, isLoading, error, removeItem, applyCoupon, removeCoupon, refresh } = useCart();
    const { showToast } = useToast();
    const { t } = useTranslation();

    // The cart is loaded once per sign-in, and prices, the coupon or another tab may have changed
    // it since. The cart already loaded stays on screen while this reloads it.
    useEffect(() => {
        refresh();
    }, [refresh]);

    // A refused change usually means this cart is out of date (say, the line was already removed
    // in another tab), so reload it as well as saying so.
    const reportFailure = (messageKey: string) => {
        refresh();
        showToast({ message: t(messageKey), variant: 'error' });
    };

    const handleRemoveItem = async (cartDetailsId: string) => {
        if (!(await removeItem(cartDetailsId))) reportFailure('cart.removeFailedToast');
    };

    const handleApplyCoupon = async (couponCode: string) => {
        if (!(await applyCoupon(couponCode))) reportFailure('cart.applyCouponFailedToast');
    };

    const handleRemoveCoupon = async () => {
        if (!(await removeCoupon())) reportFailure('cart.removeCouponFailedToast');
    };

    if (isLoading && !cart) {
        return (
            <div className="cart-page cart-page--loading">
                <p>{t('common.loading')}</p>
            </div>
        );
    }

    if (error) {
        return (
            <div className="cart-page cart-page--error">
                <p>⚠️ {error}</p>
                <button onClick={refresh}>{t('common.retry')}</button>
            </div>
        );
    }

    if (!cart || cart.cartDetails.length === 0) {
        return (
            <div className="cart-page cart-page--empty">
                <div className="empty-cart-msg">
                    <span style={{ fontSize: '4rem' }}>🛒</span>
                    <h2>{t('cart.empty')}</h2>
                    <p>{t('cart.emptyHint')}</p>
                    <Link to={ROUTES.HOME} className="cart-page__btn" style={{ textDecoration: 'none', display: 'block', textAlign: 'center' }}>
                        {t('common.back')}
                    </Link>
                </div>
            </div>
        );
    }

    return (
        <div className="cart-page">
            <PageMetadata
                title={t('meta.storeTitle', { page: t('cart.title') })}
                description={t('meta.cartDescription')}
            />
            <h1 className="cart-page__title">{t('cart.title')}</h1>

            <div className="cart-page__container">
                <div className="cart-page__items">
                    {cart.cartDetails.map((item: CartDetails) => (
                        <div key={item.id} className="cart-item">
                            <div className="cart-item__image">
                                <img src={item.product?.imageUrl || 'https://placehold.co/100x100/1e1e2e/a6adc8?text=Mango'} alt={item.product?.name} />
                            </div>
                            <div className="cart-item__details">
                                <h3 className="cart-item__name">{item.product?.name}</h3>
                                <p className="cart-item__price">${item.product?.price.toFixed(2)}</p>
                            </div>
                            <div className="cart-item__quantity">
                                <span>{t('cart.quantity')}: {item.count}</span>
                            </div>
                            <div className="cart-item__total">
                                <p>${((item.product?.price ?? 0) * item.count).toFixed(2)}</p>
                            </div>
                            <button className="cart-item__remove" onClick={() => handleRemoveItem(item.id)}>
                                🗑️
                            </button>
                        </div>
                    ))}
                </div>

                <div className="cart-page__summary">
                    <div className="summary-card">
                        <h3>{t('checkout.orderSummary')}</h3>

                        <div className="summary-row summary-row--total">
                            <span className="text-danger" style={{ fontSize: '1.3rem', fontWeight: 'bold' }}>{t('cart.total')}</span>
                            <span className="text-danger" style={{ fontSize: '1.3rem', fontWeight: 'bold' }}>
                                ${cart.cartHeader.orderTotal.toFixed(2)}
                            </span>
                        </div>

                        {cart.cartHeader.discountTotal > 0 && (
                            <div className="summary-row summary-row--discount">
                                <span className="text-success">{t('cart.orderDiscount')}</span>
                                <span className="text-success">-${cart.cartHeader.discountTotal.toFixed(2)}</span>
                            </div>
                        )}

                        <div className="cart-page__coupon">
                            {cart.cartHeader.couponCode ? (
                                <button className="coupon-btn coupon-btn--remove" onClick={handleRemoveCoupon}>
                                    {t('cart.removeCoupon')}
                                </button>
                            ) : (
                                <div className="coupon-input-group">
                                    <input type="text" id="couponCode" placeholder={t('checkout.enterCoupon')} />
                                    <button
                                        className="coupon-btn"
                                        onClick={() => {
                                            const input = document.getElementById('couponCode') as HTMLInputElement;
                                            if (input.value) handleApplyCoupon(input.value);
                                        }}
                                    >
                                        {t('checkout.apply')}
                                    </button>
                                </div>
                            )}
                        </div>

                        <Link to={ROUTES.CHECKOUT} className="cart-page__btn cart-page__btn--checkout" style={{ textDecoration: 'none', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                            {t('cart.proceedToCheckout')}
                        </Link>
                    </div>
                </div>
            </div>
        </div>
    );
}
