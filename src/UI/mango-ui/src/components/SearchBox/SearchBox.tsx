import { useEffect, useEffectEvent, useState } from 'react';
import { useTranslation } from 'react-i18next';
import './SearchBox.css';

/** How long the box waits after the last keystroke before it reports the query. */
const DEBOUNCE_MS = 300;

interface SearchBoxProps {
    /** The current query, usually read from the URL. */
    value: string;
    placeholder?: string;
    /** Called once the user pauses typing, not on every keystroke. */
    onChange: (value: string) => void;
    className?: string;
}

export const SearchBox = ({ value, onChange, placeholder, className = '' }: SearchBoxProps) => {
    const { t } = useTranslation();
    // What the user typed; ahead of `value` until the pause ends.
    const [text, setText] = useState(value);
    const [lastValue, setLastValue] = useState(value);
    // The query this box last reported, until `value` comes back with it.
    const [sent, setSent] = useState<string | null>(null);

    // `value` changed. The echo of this box's own report keeps the text, which may have grown
    // since; any other change (Back/Forward, a link that clears the query) replaces it.
    if (value !== lastValue) {
        setLastValue(value);
        if (value !== sent) setText(value);
        setSent(null);
    }

    // An effect event reads the latest onChange, so a parent re-render (a new onChange) does not
    // restart the timer.
    const report = useEffectEvent((query: string) => {
        setSent(query);
        onChange(query);
    });

    useEffect(() => {
        if (text === value) return;
        const timer = setTimeout(() => report(text), DEBOUNCE_MS);
        return () => clearTimeout(timer);
    }, [text, value]);

    return (
        <div className={`search-box ${className}`}>
            <span className="search-box__icon">🔍</span>
            <input
                type="text"
                placeholder={placeholder || t('products.searchPlaceholder')}
                value={text}
                onChange={(e) => setText(e.target.value)}
                className="search-box__input"
            />
        </div>
    );
};
