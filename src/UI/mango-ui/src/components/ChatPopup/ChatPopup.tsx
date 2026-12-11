import React, { memo, useState, useEffect, useRef, useCallback } from 'react';
import { useApi } from '@/hooks/useApi';
import { useAuth } from '@/hooks';
import { useFetch, fetchFailure } from '@/hooks/useFetch';
import { ChatDisabledError } from '@/api/chat';
import { CACHE_KEYS } from '@/constants/cacheKeys';
import { useTranslation } from 'react-i18next';
import type { ChatMessage, ChatStatus } from '@/types/chat';
import './ChatPopup.css';

/**
 * Three bouncing dots shown while the assistant composes a reply.
 *
 * The answer is generated and verified server-side before the first chunk is sent, so
 * there is a real pause with nothing to render. Without this the bubble sits empty and
 * reads as a failure.
 */
function TypingIndicator() {
    const { t } = useTranslation();
    return (
        <span className="chat-typing" role="status" aria-label={t('chat.typing')}>
            <span className="chat-typing__dot" />
            <span className="chat-typing__dot" />
            <span className="chat-typing__dot" />
        </span>
    );
}

interface ChatMessageRowProps {
    msg: ChatMessage;
    /** The assistant reply that is still waiting for its first chunk. */
    isPending: boolean;
}

/**
 * One message. Memoized: a streamed chunk replaces only its own message object and typing changes
 * none, so the other rows skip re-rendering and re-formatting their timestamps.
 */
const ChatMessageRow = memo(function ChatMessageRow({ msg, isPending }: ChatMessageRowProps) {
    const { t, i18n } = useTranslation();

    const formatMessageTime = (dateString: string) => {
        const date = new Date(dateString);
        const now = new Date();
        const yesterday = new Date(now);
        yesterday.setDate(now.getDate() - 1);

        const timeStr = date.toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' });

        if (date.toDateString() === now.toDateString()) {
            return timeStr;
        } else if (date.toDateString() === yesterday.toDateString()) {
            return t('chat.yesterday', { time: timeStr });
        } else {
            const dateOptions: Intl.DateTimeFormatOptions = {
                month: 'short',
                day: 'numeric',
                year: now.getFullYear() !== date.getFullYear() ? 'numeric' : undefined
            };
            return t('chat.dateTime', { date: date.toLocaleDateString(i18n.language, dateOptions), time: timeStr });
        }
    };

    return (
        <div className={`chat-msg chat-msg--${msg.role.toLowerCase()}`}>
            <div className={`chat-msg__bubble${isPending ? ' chat-msg__bubble--typing' : ''}`}>
                {isPending ? <TypingIndicator /> : msg.content}
            </div>
            {/* A timestamp on a reply that has not arrived yet is noise. */}
            {!isPending && (
                <span className="chat-msg__time">
                    {formatMessageTime(msg.createdAt)}
                </span>
            )}
        </div>
    );
});

const STATUS_POLL_MS = 60_000;

export function ChatPopup() {
    const { chat: chatService } = useApi();
    const { user } = useAuth();
    const { t } = useTranslation();
    const isAuthenticated = !!user;
    // Anonymous visitors make no status call. The bubble stays hidden until the answer is known.
    const { data: status, reload: reloadStatus } = useFetch<ChatStatus>(
        CACHE_KEYS.CHAT_STATUS,
        async () => {
            const result = await chatService.fetchChatStatus();
            if (result.isError || !result.data) throw fetchFailure(result.errorMessage, 'common.error');
            return result.data;
        },
        { ttl: 60_000, enabled: isAuthenticated }
    );

    // ChatPopup lives at the App root, so the status would otherwise be read once per page load.
    // Re-check it every minute while signed in; useFetch keeps the old value meanwhile (no flicker),
    // and the bubble or the input follows the new answer.
    useEffect(() => {
        if (!isAuthenticated) return;
        const id = window.setInterval(reloadStatus, STATUS_POLL_MS);
        return () => window.clearInterval(id);
    }, [isAuthenticated, reloadStatus]);

    const [isOpen, setIsOpen] = useState(false);
    const [messages, setMessages] = useState<ChatMessage[]>([]);
    const [input, setInput] = useState('');
    const [isLoading, setIsLoading] = useState(false);
    const [historyLoading, setHistoryLoading] = useState(false);
    const messagesEndRef = useRef<HTMLDivElement>(null);

    const scrollToBottom = () => {
        messagesEndRef.current?.scrollIntoView({ behavior: 'smooth' });
    };

    const loadHistory = useCallback(async () => {
        setHistoryLoading(true);
        const result = await chatService.fetchChatHistory();
        if (!result.isError && result.data) {
            // Sort by creation date
            const sorted = [...result.data].sort((a, b) =>
                new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime()
            );
            // Keep what was sent while the history loaded: it is newer than anything in it, and
            // replacing it would drop the message and the reply streaming into it.
            setMessages(prev => {
                const loaded = new Set(sorted.map(msg => msg.id));
                return [...sorted, ...prev.filter(msg => !loaded.has(msg.id))];
            });
        }
        setHistoryLoading(false);
    }, [chatService]);

    useEffect(() => {
        if (isOpen) {
            scrollToBottom();
        }
    }, [isOpen, messages]);

    useEffect(() => {
        if (isOpen && isAuthenticated && messages.length === 0) {
            setTimeout(() => {
                loadHistory();
            }, 0);
        }
    }, [isOpen, isAuthenticated, messages.length, loadHistory]);

    const handleSend = async (e: React.FormEvent) => {
        e.preventDefault();
        if (!input.trim() || isLoading) return;

        const userMessage: ChatMessage = {
            id: Date.now().toString(),
            role: 'User',
            content: input,
            createdAt: new Date().toISOString()
        };

        setMessages(prev => [...prev, userMessage]);
        setInput('');
        setIsLoading(true);

        let assistantMessageContent = '';
        const assistantMessageId = (Date.now() + 1).toString();

        setMessages(prev => [...prev, {
            id: assistantMessageId,
            role: 'Assistant',
            content: '',
            createdAt: new Date().toISOString()
        }]);

        try {
            const result = await chatService.sendMessage(
                { content: input },
                (chunk) => {
                    assistantMessageContent += chunk;
                    setMessages(prev => prev.map(msg =>
                        msg.id === assistantMessageId
                            ? { ...msg, content: assistantMessageContent }
                            : msg
                    ));
                }
            );

            if (result.isError) {
                setMessages(prev => prev.map(msg =>
                    msg.id === assistantMessageId
                        ? { ...msg, content: t('chat.error') }
                        : msg
                ));
            }
        } catch (error: unknown) {
            if (!(error instanceof ChatDisabledError)) throw error;
            setMessages(prev => prev.map(msg =>
                msg.id === assistantMessageId
                    ? { ...msg, role: 'System', content: t('chat.disabled') }
                    : msg
            ));
            // The cached status is stale; refetching hides the bubble.
            reloadStatus();
        } finally {
            setIsLoading(false);
        }
    };

    const isOff = status?.enabled === false;
    const closeWindow = () => {
        setIsOpen(false);
        // Drop the "turned off" notice (and the rest) so a later open starts fresh.
        if (isOff) setMessages([]);
    };

    // An open window outlives the switch turning off, so the refusal stays readable until closed.
    if (!isAuthenticated || (!status?.enabled && !(isOpen && isOff))) return null;

    return (
        <div className={`chat-popup ${isOpen ? 'chat-popup--open' : ''}`}>
            {!isOpen && !isOff && (
                <button
                    className="chat-toggle-btn"
                    onClick={() => setIsOpen(true)}
                    title={t('chat.open')}
                >
                    💬
                </button>
            )}

            {isOpen && (
                <div className="chat-window">
                    <div className="chat-header">
                        <div className="chat-header__info">
                            <span className="chat-header__icon">🤖</span>
                            <div>
                                <h3>{t('chat.title')}</h3>
                                <span className="chat-header__status">{t('chat.online')}</span>
                            </div>
                        </div>
                        <button className="chat-close-btn" onClick={closeWindow}>✕</button>
                    </div>

                    <div className="chat-messages">
                        {historyLoading && <div className="chat-loading">{t('chat.loadingHistory')}</div>}
                        {messages.map((msg, index) => {
                            // The assistant bubble is inserted optimistically and stays empty
                            // until the first chunk arrives. Restricted to the last message so
                            // an empty reply elsewhere in the history cannot start animating.
                            const isPending = isLoading
                                && msg.role === 'Assistant'
                                && !msg.content
                                && index === messages.length - 1;

                            return <ChatMessageRow key={msg.id} msg={msg} isPending={isPending} />;
                        })}
                        <div ref={messagesEndRef} />
                    </div>

                    <form className="chat-input-area" onSubmit={handleSend}>
                        <input
                            type="text"
                            placeholder={t('chat.placeholder')}
                            value={input}
                            onChange={(e) => setInput(e.target.value)}
                            disabled={isLoading || isOff}
                        />
                        <button type="submit" disabled={isLoading || isOff || !input.trim()}>
                            {isLoading ? <span className="chat-spinner" aria-label={t('chat.sending')} /> : '➤'}
                        </button>
                    </form>
                </div>
            )}
        </div>
    );
}
