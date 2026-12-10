import { memo } from 'react';
import { useNavigate, Link } from 'react-router-dom';
import { useAuth, useCart, useTheme } from '@/hooks';
import { useTranslation } from 'react-i18next';
import { LanguageSelector } from './LanguageSelector';
import { ROUTES } from '@/constants';
import { Roles, hasRole } from '@/constants/roles';
import './Navbar.css';

/**
 * The cart link and its count. Memoized and reading only the cart context, so the navbar's renders
 * for auth changes (userinfo loads, token renewals) skip it.
 */
const CartBadge = memo(function CartBadge() {
    const { cartCount } = useCart();

    return (
        <Link to={ROUTES.CART} className="navbar__cart" style={{ cursor: 'pointer', position: 'relative', marginRight: '20px', textDecoration: 'none' }}>
            <span style={{ fontSize: '1.4rem' }}>🛒</span>
            {cartCount > 0 && (
                <span className="navbar__cart-count">{cartCount}</span>
            )}
        </Link>
    );
});

export function Navbar() {
    const { user, userInfo, isLoading, login, logout } = useAuth();
    const { theme, toggleTheme } = useTheme();
    const navigate = useNavigate();
    const { t } = useTranslation();

    return (
        <nav className="navbar">
            <div className="navbar__brand" onClick={() => navigate('/')} style={{ cursor: 'pointer' }}>
                <span className="navbar__logo">🥭</span>
                <span className="navbar__name">{t('app.name')}</span>
            </div>
            <div className="navbar__actions">
                <LanguageSelector />
                <button
                    className="navbar__theme-toggle"
                    onClick={toggleTheme}
                    title={theme === 'dark' ? t('nav.switchToLight') : t('nav.switchToDark')}
                >
                    {theme === 'dark' ? '🌞' : '🌙'}
                </button>
                {!isLoading && (
                    user ? (
                        <div className="navbar__user">
                            <CartBadge />
                            <Link to={ROUTES.ORDERS} className="navbar__link" style={{ marginRight: '15px' }}>
                                {t('nav.orders')}
                            </Link>
                            {hasRole(userInfo?.role, Roles.Admin) && (
                                <>
                                    <Link to={ROUTES.ADMIN_PRODUCTS} className="navbar__link" style={{ marginRight: '15px' }}>
                                        ⚙️ {t('nav.admin')}
                                    </Link>
                                    <Link to={ROUTES.ADMIN_COUPONS} className="navbar__link" style={{ marginRight: '15px' }}>
                                        {t('nav.coupons')}
                                    </Link>
                                    <Link to={ROUTES.ADMIN_CHECKOUT_HEALTH} className="navbar__link" style={{ marginRight: '15px' }}>
                                        {t('nav.checkoutHealth')}
                                    </Link>
                                    <Link to={ROUTES.ADMIN_INVENTORY} className="navbar__link" style={{ marginRight: '15px' }}>
                                        {t('nav.inventory')}
                                    </Link>
                                    <Link to={ROUTES.ADMIN_SETTINGS} className="navbar__link" style={{ marginRight: '15px' }}>
                                        {t('nav.settings')}
                                    </Link>
                                </>
                            )}
                            <span className="navbar__user-name">
                                {userInfo?.given_name || userInfo?.name || user.profile.name || user.profile.email || t('nav.userFallback')}
                            </span>
                            <button className="navbar__btn navbar__btn--logout" onClick={logout}>
                                {t('nav.logout')}
                            </button>
                        </div>
                    ) : (
                        <button className="navbar__btn navbar__btn--login" onClick={login}>
                            {t('nav.login')}
                        </button>
                    )
                )}
            </div>
        </nav>
    );
}
