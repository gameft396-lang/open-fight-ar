import React, { useRef, useState } from 'react';
import { Flame, RotateCcw, Save, SlidersHorizontal, Target, X, Zap } from 'lucide-react';
import type { HudControlKey, HudLayout } from '../types/game';
import { cloneDefaultHudLayout } from '../services/profile';

interface HudLayoutEditorProps {
  initialLayout: HudLayout;
  onSave: (layout: HudLayout, customized: boolean) => void;
  onClose: () => void;
  overlayMode?: boolean;
}

const CONTROL_LABELS: Record<HudControlKey, string> = {
  fire: 'FIRE Button',
  reload: 'RELOAD Button',
  aim: 'AIM Button',
  tech: 'TECH Gadget',
  vitals: 'Health & Ammo Box',
};

export const HudLayoutEditor: React.FC<HudLayoutEditorProps> = ({
  initialLayout,
  onSave,
  onClose,
  overlayMode = false,
}) => {
  const stageRef = useRef<HTMLDivElement | null>(null);
  const [draft, setDraft] = useState<HudLayout>(() => ({
    vitals: { ...initialLayout.vitals },
    aim: { ...initialLayout.aim },
    tech: { ...initialLayout.tech },
    reload: { ...initialLayout.reload },
    fire: { ...initialLayout.fire },
  }));
  const [selected, setSelected] = useState<HudControlKey>('fire');
  const dragKeyRef = useRef<HudControlKey | null>(null);

  const updatePosFromPointer = (key: HudControlKey, clientX: number, clientY: number) => {
    const stage = stageRef.current;
    if (!stage) return;
    const rect = stage.getBoundingClientRect();
    const xPct = Math.round(Math.max(8, Math.min(92, ((clientX - rect.left) / rect.width) * 100)));
    const yPct = Math.round(Math.max(14, Math.min(91, ((clientY - rect.top) / rect.height) * 100)));
    setDraft((prev) => ({
      ...prev,
      [key]: { ...prev[key], xPct, yPct },
    }));
  };

  const handleReset = () => {
    setDraft(cloneDefaultHudLayout());
  };

  return (
    <div className={overlayMode ? 'hud-editor-overlay' : 'hud-editor-inline'}>
      <div className="hud-editor-bar">
        <div className="hud-editor-title">
          <SlidersHorizontal size={16} />
          <strong>Custom AR HUD — Drag any control to move</strong>
        </div>
        <div className="row-actions">
          <button
            className="btn-secondary"
            onClick={() => {
              const def = cloneDefaultHudLayout();
              setDraft(def);
              onSave(def, false);
            }}
          >
            Reset Default
          </button>
          <button className="btn-secondary" onClick={onClose}>
            <X size={15} /> Cancel
          </button>
          <button className="btn-primary" onClick={() => onSave(draft, true)}>
            <Save size={15} /> Save Layout
          </button>
        </div>
      </div>

      <div className="hud-editor-controls">
        <span className="muted">
          Selected: <strong>{CONTROL_LABELS[selected]}</strong> ({draft[selected].xPct}%,{' '}
          {draft[selected].yPct}%)
        </span>
        <label className="hud-scale-label">
          <span>Size: {Math.round(draft[selected].scale * 100)}%</span>
          <input
            type="range"
            min={0.75}
            max={1.45}
            step={0.05}
            value={draft[selected].scale}
            onChange={(e) => {
              const scale = Number(e.target.value);
              setDraft((prev) => ({
                ...prev,
                [selected]: { ...prev[selected], scale },
              }));
            }}
          />
        </label>
        <button className="chip" onClick={handleReset}>
          <RotateCcw size={13} /> Center / Reset Preview
        </button>
      </div>

      <div
        ref={stageRef}
        className="hud-editor-stage"
        onPointerMove={(e) => {
          if (!dragKeyRef.current) return;
          updatePosFromPointer(dragKeyRef.current, e.clientX, e.clientY);
        }}
        onPointerUp={() => {
          dragKeyRef.current = null;
        }}
        onPointerCancel={() => {
          dragKeyRef.current = null;
        }}
      >
        <div className="hud-editor-crosshair">+</div>

        {(Object.keys(draft) as HudControlKey[]).map((key) => {
          const pos = draft[key];
          const isSel = selected === key;
          return (
            <div
              key={key}
              className={`hud-drag-item ${key === 'fire' ? 'is-fire' : ''} ${key === 'vitals' ? 'is-vitals' : ''} ${isSel ? 'selected' : ''}`}
              style={{
                left: `${pos.xPct}%`,
                top: `${pos.yPct}%`,
                transform: `translate(-50%, -50%) scale(${pos.scale})`,
              }}
              onPointerDown={(e) => {
                e.preventDefault();
                e.stopPropagation();
                setSelected(key);
                dragKeyRef.current = key;
                (e.currentTarget as HTMLElement).setPointerCapture?.(e.pointerId);
              }}
              onPointerMove={(e) => {
                if (dragKeyRef.current !== key) return;
                updatePosFromPointer(key, e.clientX, e.clientY);
              }}
              onPointerUp={() => {
                dragKeyRef.current = null;
              }}
            >
              {key === 'fire' && (
                <div className="hud-fire-btn">
                  <Flame size={20} />
                  <span>FIRE</span>
                </div>
              )}
              {key === 'reload' && (
                <div className="hud-btn">
                  <RotateCcw size={16} />
                  <span>RELOAD</span>
                </div>
              )}
              {key === 'aim' && (
                <div className="hud-btn">
                  <Target size={16} />
                  <span>AIM</span>
                </div>
              )}
              {key === 'tech' && (
                <div className="hud-btn">
                  <Zap size={16} />
                  <span>TECH</span>
                </div>
              )}
              {key === 'vitals' && (
                <div className="vitals-box preview-vitals">
                  <div className="vitals-row">
                    <span>HEALTH</span>
                    <strong>200/200</strong>
                  </div>
                  <div className="hp-track">
                    <div className="hp-fill" style={{ width: '82%' }} />
                  </div>
                  <div className="vitals-row">
                    <span>AMMO</span>
                    <strong>30/30</strong>
                  </div>
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
};
