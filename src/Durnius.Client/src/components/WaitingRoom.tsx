import { useState } from "react";
import type { LobbyStateDto } from "../lib/protocol";

interface WaitingRoomProps {
  gameLabel: string;
  lobbyName?: string;
  lobbyId?: string;
  blurb: string;
  connected: boolean;
  lobby: LobbyStateDto | null;
  error: string | null;
  onJoin: () => void;
  onLeave: () => void;
}

/** Shared waiting panel: join a selected lobby and watch seats fill up. */
export default function WaitingRoom({
  gameLabel,
  lobbyName,
  lobbyId,
  blurb,
  connected,
  lobby,
  error,
  onJoin,
  onLeave,
}: WaitingRoomProps) {
  const [copied, setCopied] = useState(false);
  const title = lobby?.name ?? lobbyName ?? `${gameLabel} lobby`;
  const shareId = lobby?.id ?? lobbyId;
  const isPrivate = lobby?.isPrivate ?? false;

  async function copyLink() {
    if (!shareId) return;
    const link = `${window.location.origin}/join/${shareId}`;
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1500);
    } catch {
      // Fallback: copy the raw id.
      await navigator.clipboard.writeText(shareId);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1500);
    }
  }

  return (
    <div className="panel waiting">
      {lobby ? (
        <>
          <h2>{title}</h2>
          <p className="muted">Waiting for players to join.</p>
          <div className="seats">
            {Array.from({ length: lobby.capacity }, (_, index) => {
              const name = lobby.players[index];
              return name ? (
                <span key={index} className="seat seat-filled">
                  {name}
                </span>
              ) : (
                <span key={index} className="seat seat-empty">
                  <span className="pulse-dot" aria-hidden="true" />
                  Waiting…
                </span>
              );
            })}
          </div>
          <p className="muted">
            {lobby.count}/{lobby.capacity} players — the match starts as soon
            as the table is full.
          </p>
          <p className="muted">
            {lobby.buyIn > 0
              ? `Buy-in: ${lobby.buyIn} gold — the winner takes the whole pot. Leaving before the match starts refunds your buy-in.`
              : "Free lobby — no buy-in."}
          </p>
          {isPrivate && shareId && (
            <div className="share-row">
              <span className="muted">Private lobby ID:</span>
              <code className="share-id">{shareId}</code>
              <button type="button" className="btn btn-sm" onClick={() => void copyLink()}>
                {copied ? "Copied" : "Copy link"}
              </button>
            </div>
          )}
          <button type="button" className="btn" onClick={onLeave}>
            Leave match
          </button>
        </>
      ) : (
        <>
          <h2>{title}</h2>
          <p className="muted">{blurb}</p>
          <p className="muted">
            {connected
              ? "Joining selected lobby…"
              : "Connecting…"}
          </p>
          <div className="waiting-actions">
            <button
              type="button"
              className="btn btn-primary"
              onClick={onJoin}
              disabled={!connected}
            >
              {connected ? "Retry join" : "Connecting…"}
            </button>
            <button type="button" className="btn" onClick={onLeave}>
              Leave match
            </button>
          </div>
        </>
      )}
      {error && (
        <div className="alert alert-error" role="alert">
          {error}
        </div>
      )}
    </div>
  );
}
