import type { CardDto } from "../lib/cards";
import { CARD_LABELS, SUIT_SYMBOLS } from "../lib/cards";
import { useEquippedSkin } from "../lib/skins";

interface PlayingCardProps {
  card?: CardDto;
  /** Renders a card back instead of a face. */
  faceDown?: boolean;
  size?: "md" | "sm";
  /**
   * Skin theme to paint with. Defaults to the player's equipped skin;
   * pass an explicit id (or null) to override, e.g. in the shop previews.
   */
  skin?: number | null;
}

export default function PlayingCard({
  card,
  faceDown = false,
  size = "md",
  skin,
}: PlayingCardProps) {
  const equippedSkin = useEquippedSkin();
  const skinId = skin === undefined ? equippedSkin : skin;
  const sizeClass = size === "sm" ? " pcard-sm" : "";
  const skinClass = skinId ? ` pcard-skin${skinId}` : "";

  if (faceDown || !card) {
    return (
      <span
        className={`pcard pcard-back${skinClass}${sizeClass}`}
        aria-hidden="true"
      />
    );
  }

  const red = card.suit === "hearts" || card.suit === "diamonds";
  const corner = (
    <>
      <span>{CARD_LABELS[card.value]}</span>
      <span className="pcard-corner-suit">{SUIT_SYMBOLS[card.suit]}</span>
    </>
  );

  return (
    <span
      className={`pcard${red ? " pcard-red" : ""}${skinClass}${sizeClass}`}
      role="img"
      aria-label={`${card.value} of ${card.suit}`}
    >
      <span className="pcard-corner" aria-hidden="true">
        {corner}
      </span>
      <span className="pcard-pip" aria-hidden="true">
        {SUIT_SYMBOLS[card.suit]}
      </span>
      <span className="pcard-corner pcard-corner-bottom" aria-hidden="true">
        {corner}
      </span>
    </span>
  );
}
