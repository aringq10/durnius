import { useCallback, useEffect, useState } from "react";
import FormErrors from "../components/FormErrors";
import PlayingCard from "../components/PlayingCard";
import {
  buySkin,
  equipSkin,
  errorMessages,
  getCurrentAccount,
  getSkins,
  unequipSkin,
} from "../lib/api";
import type { Skin } from "../lib/api";
import { notifyGoldChanged } from "../lib/gold";
import { setEquippedSkin } from "../lib/skins";

/**
 * The skin shop: three fixed card skins, bought with gold and equipped to
 * change how every card the player renders looks.
 */
export default function Shop() {
  const [skins, setSkins] = useState<Skin[]>([]);
  const [gold, setGold] = useState<number | null>(null);
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [errors, setErrors] = useState<string[]>([]);
  const [success, setSuccess] = useState("");

  const refresh = useCallback(async () => {
    try {
      const catalogue = await getSkins();
      setSkins(catalogue);
      const equipped = catalogue.find((skin) => skin.equipped);
      setEquippedSkin(equipped ? equipped.id : null);
    } catch (error) {
      setErrors(errorMessages(error));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void refresh();
    // The gold figure lives in this page only, so pull it straight away
    // instead of waiting for the top bar's slow poll.
    getCurrentAccount()
      .then((account) => setGold(account.gold))
      .catch(() => setGold(null));
  }, [refresh]);

  async function run(skin: Skin, action: "buy" | "equip" | "unequip") {
    setErrors([]);
    setSuccess("");
    setBusyId(skin.id);

    try {
      if (action === "buy") {
        await buySkin(skin.id);
        setSuccess(`You bought ${skin.name} for ${skin.price} gold.`);
        setGold((current) =>
          current === null ? current : Math.max(0, current - skin.price)
        );
        notifyGoldChanged();
      } else if (action === "equip") {
        await equipSkin(skin.id);
        setSuccess(`${skin.name} is now active on your cards.`);
      } else {
        await unequipSkin();
        setSuccess("Your cards are back to the classic look.");
      }
      await refresh();
    } catch (error) {
      setErrors(errorMessages(error));
    } finally {
      setBusyId(null);
    }
  }

  return (
    <>
      <div className="page-head shop-head">
        <div>
          <h1>Skin Shop</h1>
          <p className="muted">
            Dress up your cards — skins change how every card you play looks.
          </p>
        </div>
        <span
          className="gold-chip gold-chip-lg"
          title="Your gold"
          aria-live="polite"
        >
          <span className="gold-coin" aria-hidden="true" />
          <span className="gold-amount">
            {gold === null ? "…" : gold.toLocaleString()}
          </span>
          <span className="gold-label">gold</span>
        </span>
      </div>

      <FormErrors errors={errors} />
      {success && (
        <div className="alert alert-success" role="status">
          {success}
        </div>
      )}

      {loading ? (
        <p className="muted">Loading the catalogue…</p>
      ) : (
        <div className="shop-grid">
          {skins.map((skin) => {
            const affordable = gold !== null && gold >= skin.price;
            const busy = busyId === skin.id;

            return (
              <article
                key={skin.id}
                className={`panel shop-card${
                  skin.equipped ? " shop-card-equipped" : ""
                }`}
              >
                {/* Two live previews: a face and a card back, painted with
                    the real skin CSS — no images anywhere. */}
                <div className="shop-preview" aria-hidden="true">
                  <PlayingCard
                    skin={skin.id}
                    card={{ suit: "spades", value: "ace" }}
                  />
                  <PlayingCard skin={skin.id} faceDown />
                </div>

                <div className="shop-card-body">
                  <div className="shop-card-title">
                    <h2>{skin.name}</h2>
                    {skin.equipped && (
                      <span className="shop-equipped-tag">Equipped</span>
                    )}
                    {!skin.equipped && skin.owned && (
                      <span className="shop-owned-tag">Owned</span>
                    )}
                  </div>

                  <p className="shop-price">
                    <span className="gold-coin" aria-hidden="true" />
                    {skin.price} gold
                  </p>

                  {skin.equipped ? (
                    <button
                      type="button"
                      className="btn btn-block"
                      disabled={busy}
                      onClick={() => void run(skin, "unequip")}
                    >
                      {busy ? "Unequipping…" : "Unequip"}
                    </button>
                  ) : skin.owned ? (
                    <button
                      type="button"
                      className="btn btn-primary btn-block"
                      disabled={busy}
                      onClick={() => void run(skin, "equip")}
                    >
                      {busy ? "Equipping…" : "Equip"}
                    </button>
                  ) : (
                    <button
                      type="button"
                      className="btn btn-primary btn-block"
                      disabled={busy || !affordable}
                      onClick={() => void run(skin, "buy")}
                      title={
                        affordable ? undefined : "Not enough gold"
                      }
                    >
                      {busy
                        ? "Buying…"
                        : affordable
                          ? `Buy for ${skin.price}`
                          : "Not enough gold"}
                    </button>
                  )}
                </div>
              </article>
            );
          })}
        </div>
      )}
    </>
  );
}
