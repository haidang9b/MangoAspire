import { useTranslation } from 'react-i18next';
import type { StockLevel } from '@/types';

interface StockBarChartProps {
    /** Rendered in the order given (the server sends lowest stock first). */
    products: StockLevel[];
    threshold: number;
}

/**
 * Horizontal bar chart of stock per product. Low stock is never signalled by colour alone: a low
 * row also carries a warning icon and the text "Low stock", sits left of the dashed threshold
 * line, and sorts to the top. The rows are an ordered list, so assistive technology reads each
 * as "name, value, Low stock"; the bars and the line are decorative.
 */
export function StockBarChart({ products, threshold }: StockBarChartProps) {
    const { t } = useTranslation();

    // At least 1, so an all-zero catalogue with a zero threshold cannot divide by zero; and at
    // least the threshold, so the line always sits inside the track.
    const scaleMax = Math.max(threshold, 1, ...products.map(p => p.stock));
    const percent = (value: number) => `${(value / scaleMax) * 100}%`;
    const thresholdRatio = threshold / scaleMax;
    const thresholdLeft = percent(threshold);
    // Centre the label on the line, but anchor it to the line's inner side near either edge so it
    // never hangs off the track.
    const labelShift = thresholdRatio < 0.15 ? '0' : thresholdRatio > 0.85 ? '-100%' : '-50%';

    return (
        <div className="stock-chart">
            <div className="stock-chart__axis" aria-hidden="true">
                <span className="stock-chart__axis-track">
                    <span
                        className="stock-chart__threshold-label"
                        style={{ left: thresholdLeft, transform: `translateX(${labelShift})` }}
                    >
                        {t('inventory.reorderAt', { threshold })}
                    </span>
                </span>
            </div>

            {/* role="list": Safari drops the list role from an <ol> styled with list-style: none. */}
            <ol className="stock-chart__rows" role="list" aria-label={t('inventory.chartLabel')}>
                {products.map(p => (
                    <li key={p.id} className={`stock-chart__row${p.isLowStock ? ' stock-chart__row--low' : ''}`}>
                        <span className="stock-chart__name">{p.name}</span>

                        <span className="stock-chart__track" aria-hidden="true">
                            <span
                                className={`stock-chart__bar${p.isLowStock ? ' stock-chart__bar--low' : ''}`}
                                // A sliver stays visible for tiny non-zero stock; zero stays empty
                                // and its value column reads "0".
                                style={{ width: percent(p.stock), minWidth: p.stock > 0 ? 3 : 0 }}
                            />
                            <span className="stock-chart__threshold" style={{ left: thresholdLeft }} />
                        </span>

                        <span className="stock-chart__value">{p.stock}</span>

                        <span className="stock-chart__status">
                            {p.isLowStock && (
                                <>
                                    <span className="stock-chart__icon" aria-hidden="true">⚠</span>
                                    {t('inventory.lowStock')}
                                </>
                            )}
                        </span>
                    </li>
                ))}
            </ol>
        </div>
    );
}
