/**
 * Tiny event bus for gold balance changes. GoldDisplay subscribes and
 * re-fetches immediately after a purchase, buy-in charge or payout instead of
 * waiting for its slow periodic refresh.
 */
type GoldListener = () => void;

const listeners = new Set<GoldListener>();

export function notifyGoldChanged(): void {
  for (const listener of [...listeners]) {
    listener();
  }
}

export function subscribeToGold(listener: GoldListener): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}
