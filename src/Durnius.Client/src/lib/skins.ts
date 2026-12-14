import { useSyncExternalStore } from "react";
import { getCurrentAccount } from "./api";

/**
 * The skin applied to the signed-in player's cards.
 *
 * Kept in a module-level store (instead of prop-drilling through both game
 * pages) so every <PlayingCard> anywhere in the tree re-renders the moment a
 * skin is equipped in the shop.
 */

let currentSkinId: number | null = null;
let loaded = false;
const listeners = new Set<() => void>();

function emit() {
  for (const listener of listeners) {
    listener();
  }
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** Called after buying/equipping so open games pick the change up at once. */
export function setEquippedSkin(skinId: number | null): void {
  if (currentSkinId === skinId) return;
  currentSkinId = skinId;
  emit();
}

/** The last known skin id; null until loaded or when nothing is equipped. */
export function getEquippedSkin(): number | null {
  return currentSkinId;
}

/**
 * Loads the equipped skin once per session. Safe to call often — only the
 * first call hits the API, and a later equip() re-syncs the cache directly.
 */
export async function loadEquippedSkin(force = false): Promise<number | null> {
  if (loaded && !force) return currentSkinId;
  try {
    const account = await getCurrentAccount();
    loaded = true;
    setEquippedSkin(account.currentSkinId);
  } catch {
    // Not signed in (or transient failure): leave the current value alone.
  }
  return currentSkinId;
}

/** React view of the equipped skin id; re-renders when it changes. */
export function useEquippedSkin(): number | null {
  return useSyncExternalStore(subscribe, getEquippedSkin, getEquippedSkin);
}
