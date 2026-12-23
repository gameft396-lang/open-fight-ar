import React, { useState } from 'react';
import { Award, Coins, PackageOpen, Zap } from 'lucide-react';
import type { GameSpec, PlayerProfile, SupplyDropSpec } from '../types/game';
import { rollSupplyDrop, type DropReward } from '../services/profile';
import { soundEngine } from '../services/audio';
import { SupplyChest3D } from './SupplyChest3D';

interface SupplyDropsViewProps {
  spec: GameSpec;
  profile: PlayerProfile;
  onUpdateProfile: (next: PlayerProfile) => void;
}

export const SupplyDropsView: React.FC<SupplyDropsViewProps> = ({
  spec,
  profile,
  onUpdateProfile,
}) => {
  const [openingDrop, setOpeningDrop] = useState<SupplyDropSpec | null>(null);
  const [chestStage, setChestStage] = useState<'idle' | 'shaking' | 'opened'>('idle');
  const [lastReward, setLastReward] = useState<DropReward | null>(null);

  const openCrate = (drop: SupplyDropSpec) => {
    if (profile.coins < drop.xpCost || chestStage === 'shaking') return;
    setOpeningDrop(drop);
    setChestStage('shaking');
    setLastReward(null);
    soundEngine.playCrateOpen();

    const { nextProfile, reward } = rollSupplyDrop(spec, drop, profile);
    onUpdateProfile(nextProfile);

    window.setTimeout(() => {
      setChestStage('opened');
      setLastReward(reward);
    }, 950);
  };

  return (
    <div className="drops-grid">
      <div className="panel">
        <div className="panel-head">
          <div>
            <h2><PackageOpen size={18} /> Supply Chests & Armory Drops</h2>
            <p className="muted">
              Spend Coins earned by playing Solo or Squad matches to open animated Supply Chests for Skins, Attachments, and Tag Cards.
            </p>
          </div>
          <div className="credits-badge">
            <Coins size={15} /> {profile.coins} COINS
          </div>
        </div>

        {/* Realistic 3D Supply Chest Stage (interactive preview + hinge/spark open animation) */}
        <div
          className={`chest-stage ${chestStage}`}
          style={{ borderColor: lastReward?.color || openingDrop?.color || '#cbd5e1' }}
        >
          <SupplyChest3D
            rarityColor={lastReward?.color || openingDrop?.color || '#0284c7'}
            stage={chestStage}
          />

          {!openingDrop && (
            <p className="chest-status muted">
              Select any Supply Chest below to crack its hydraulic latches in 3D.
            </p>
          )}

          {chestStage === 'shaking' && openingDrop && (
            <p className="chest-status">UNLATCHING {openingDrop.name.toUpperCase()}...</p>
          )}

          {chestStage === 'opened' && lastReward && (
            <div className="reward-reveal" style={{ borderColor: lastReward.color }}>
              <span className="badge" style={{ color: lastReward.color, borderColor: lastReward.color }}>
                {lastReward.rarity.toUpperCase()} UNLOCKED
              </span>
              <h3>{lastReward.name}</h3>
              {lastReward.duplicateBonusXp && (
                <p className="muted">Duplicate converted into +{lastReward.duplicateBonusXp} Bonus XP!</p>
              )}
            </div>
          )}
        </div>

        <div className="crate-grid">
          {spec.supplyDrops.map((drop) => {
            const affordable = profile.coins >= drop.xpCost;
            return (
              <div key={drop.id} className="crate-card" style={{ borderColor: drop.color }}>
                <span className="badge" style={{ color: drop.color, borderColor: drop.color }}>
                  {drop.rarity.toUpperCase()}
                </span>
                <h3>{drop.name}</h3>
                <p className="muted">Guaranteed {drop.guaranteedMinRarity}+ drop</p>
                <button
                  className="btn-primary"
                  disabled={!affordable || chestStage === 'shaking'}
                  onClick={() => openCrate(drop)}
                >
                  Open ({drop.xpCost} Coins)
                </button>
              </div>
            );
          })}
        </div>
      </div>

      <div className="panel">
        <div className="section-block">
          <h3><Zap size={15} /> Tactical Power-Up Slot</h3>
          <div className="att-list">
            {spec.throwables.map((g) => {
              const active = profile.selectedGadgetId === g.id;
              return (
                <button
                  key={g.id}
                  onClick={() => onUpdateProfile({ ...profile, selectedGadgetId: g.id })}
                  className={`att-card ${active ? 'active' : ''}`}
                >
                  <div>
                    <strong>{g.name}</strong>
                    <p className="muted">
                      Cooldown: {g.cooldownMs / 1000}s • Effect: {g.effect.replace(/_/g, ' ')}
                    </p>
                  </div>
                  <span className="tier-pill">{active ? 'EQUIPPED' : 'SELECT'}</span>
                </button>
              );
            })}
          </div>
        </div>

        <div className="section-block">
          <h3><Award size={15} /> Tag Cards ({profile.unlockedTagCards.length}/{spec.tagCards.length})</h3>
          <div className="tagcard-list">
            {spec.tagCards.map((card) => {
              const unlocked = profile.unlockedTagCards.includes(card.id);
              const active = profile.selectedTagCardId === card.id;
              return (
                <button
                  key={card.id}
                  disabled={!unlocked}
                  onClick={() => onUpdateProfile({ ...profile, selectedTagCardId: card.id })}
                  className={`tagcard-item ${active ? 'active' : ''}`}
                  style={{ borderColor: active ? card.accent : undefined }}
                >
                  <strong style={{ color: card.accent }}>{card.title}</strong>
                  <span>{card.subtitle}</span>
                  <small>{unlocked ? (active ? 'ACTIVE CARD' : 'EQUIP') : 'UNLOCK IN CHESTS'}</small>
                </button>
              );
            })}
          </div>
        </div>
      </div>
    </div>
  );
};
