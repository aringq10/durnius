import { useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import { useAuth } from "../auth/AuthContext";
import { CHAT_MAX_LENGTH } from "../lib/protocol";
import type { ChatMessageDto } from "../lib/protocol";

interface ChatPanelProps {
  messages: ChatMessageDto[];
  error: string | null;
  disabled: boolean;
  onSend: (text: string) => Promise<void>;
}

function formatTime(value: string): string {
  return new Date(value).toLocaleTimeString([], {
    hour: "2-digit",
    minute: "2-digit",
  });
}

export default function ChatPanel({
  messages,
  error,
  disabled,
  onSend,
}: ChatPanelProps) {
  const { username } = useAuth();
  const [draft, setDraft] = useState("");
  const listRef = useRef<HTMLUListElement>(null);

  useEffect(() => {
    const list = listRef.current;
    if (list) {
      list.scrollTop = list.scrollHeight;
    }
  }, [messages]);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const text = draft.trim();
    if (!text || disabled) {
      return;
    }

    setDraft("");
    await onSend(text);
  }

  return (
    <section className="panel chat" aria-label="Table chat">
      <h2>Table chat</h2>
      <ul className="chat-messages" ref={listRef} aria-live="polite">
        {messages.length === 0 ? (
          <li className="chat-empty muted">No messages yet. Say hello!</li>
        ) : (
          messages.map((message, index) => (
            <li
              key={`${message.sentAt}-${index}`}
              className={`chat-message${
                message.username === username ? " chat-message-own" : ""
              }`}
            >
              <span className="chat-author">{message.username}</span>
              <span className="chat-text">{message.text}</span>
              <time className="chat-time" dateTime={message.sentAt}>
                {formatTime(message.sentAt)}
              </time>
            </li>
          ))
        )}
      </ul>
      {error && (
        <div className="alert alert-error" role="alert">
          {error}
        </div>
      )}
      <form className="chat-form" onSubmit={(event) => void handleSubmit(event)}>
        <input
          className="input"
          value={draft}
          maxLength={CHAT_MAX_LENGTH}
          onChange={(event) => setDraft(event.target.value)}
          placeholder="Type a message…"
          aria-label="Chat message"
          autoComplete="off"
          disabled={disabled}
        />
        <button
          type="submit"
          className="btn btn-primary"
          disabled={disabled || draft.trim() === ""}
        >
          Send
        </button>
      </form>
    </section>
  );
}
