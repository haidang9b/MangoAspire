import { Link } from 'react-router-dom';
import type { Product } from '@/types';
import { useTranslation } from 'react-i18next';
import './ProductCard.css';

interface Props {
    product: Product;
}

export function ProductCard({ product }: Props) {
    const { t } = useTranslation();
    const placeholder = `https://placehold.co/400x280/1e1e2e/a6adc8?text=${encodeURIComponent(product.name)}`;
    const imgSrc = product.imageUrl || placeholder;

    return (
        <article className="product-card">
            <div className="product-card__image-container">
                <img
                    src={imgSrc}
                    alt={product.name}
                    className="product-card__img"
                    loading="lazy"
                    decoding="async"
                    // Fall back once: if the placeholder fails too, setting it again would loop.
                    onError={(e) => {
                        if (e.currentTarget.getAttribute('src') !== placeholder) e.currentTarget.src = placeholder;
                    }}
                />
            </div>
            <div className="product-card__body">
                <h3 className="product-card__title text-success">{product.name}</h3>
                <span className="badge-tag mb-2">{product.catalogType?.type ?? t('products.defaultCategory')}</span>
                <div className="product-card__description">{product.description}</div>

                <div className="product-card__actions-row">
                    <div className="product-card__price-col">
                        <span className="product-card__price-text">
                            ${product.price.toFixed(2)}
                        </span>
                    </div>
                    <div className="product-card__btn-col">
                        <Link
                            to={`/product/${encodeURIComponent(product.id)}`}
                            className="btn-secondary w-full"
                            style={{ fontSize: '0.9rem', height: '40px', padding: '0 12px' }}
                        >
                            {t('products.details')}
                        </Link>
                    </div>
                </div>
            </div>
        </article>
    );
}
