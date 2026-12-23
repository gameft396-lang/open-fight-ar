import React, { useEffect, useRef } from 'react';
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';

interface SupplyChest3DProps {
  rarityColor: string;
  stage: 'idle' | 'shaking' | 'opened';
}

export const SupplyChest3D: React.FC<SupplyChest3DProps> = ({ rarityColor, stage }) => {
  const hostRef = useRef<HTMLDivElement | null>(null);
  const stageRef = useRef(stage);
  stageRef.current = stage;
  const stageChangedAtRef = useRef(performance.now());
  const accentColorRef = useRef(rarityColor);
  accentColorRef.current = rarityColor;

  useEffect(() => {
    stageChangedAtRef.current = performance.now();
  }, [stage, rarityColor]);

  useEffect(() => {
    const container = hostRef.current;
    if (!container) return;

    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(
      42,
      container.clientWidth / Math.max(1, container.clientHeight),
      0.1,
      30
    );
    camera.position.set(0, 1.15, 2.35);
    camera.lookAt(0, 0.25, 0);

    const renderer = new THREE.WebGLRenderer({
      antialias: true,
      alpha: true,
      powerPreference: 'high-performance',
    });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.5));
    renderer.setSize(container.clientWidth, container.clientHeight);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.45;
    container.innerHTML = '';
    container.appendChild(renderer.domElement);

    const pmrem = new THREE.PMREMGenerator(renderer);
    const envTarget = pmrem.fromScene(new RoomEnvironment(), 0.04);
    scene.environment = envTarget.texture;

    scene.add(new THREE.HemisphereLight(0xffffff, 0x334155, 1.1));
    const key = new THREE.DirectionalLight(0xffffff, 2.4);
    key.position.set(2.2, 3.5, 2.8);
    scene.add(key);

    const coreLight = new THREE.PointLight(new THREE.Color(accentColorRef.current), 0, 5);
    coreLight.position.set(0, 0.35, 0);
    scene.add(coreLight);

    // Pedestal floor shadow disc
    const discGeo = new THREE.CircleGeometry(0.95, 36);
    const discMat = new THREE.MeshStandardMaterial({
      color: 0xe2e8f0,
      roughness: 0.85,
      metalness: 0.1,
    });
    const disc = new THREE.Mesh(discGeo, discMat);
    disc.rotation.x = -Math.PI / 2;
    disc.position.y = -0.34;
    scene.add(disc);

    const crateRoot = new THREE.Group();
    scene.add(crateRoot);

    const gunmetalMat = new THREE.MeshStandardMaterial({
      color: 0x1e293b,
      metalness: 0.86,
      roughness: 0.28,
    });
    const armorTrimMat = new THREE.MeshStandardMaterial({
      color: 0x475569,
      metalness: 0.9,
      roughness: 0.22,
    });
    const glowMat = new THREE.MeshStandardMaterial({
      color: new THREE.Color(accentColorRef.current),
      emissive: new THREE.Color(accentColorRef.current),
      emissiveIntensity: 2.2,
      roughness: 0.2,
      metalness: 0.3,
    });

    // Crate Base Vault
    const baseMesh = new THREE.Mesh(new THREE.BoxGeometry(1.1, 0.5, 0.72), gunmetalMat);
    baseMesh.position.y = -0.06;
    crateRoot.add(baseMesh);

    // Metallic corner reinforcement bars
    const barGeo = new THREE.BoxGeometry(1.16, 0.08, 0.78);
    const bottomRim = new THREE.Mesh(barGeo, armorTrimMat);
    bottomRim.position.y = -0.28;
    const midRim = new THREE.Mesh(barGeo, armorTrimMat);
    midRim.position.y = 0.18;
    crateRoot.add(bottomRim, midRim);

    // Neon energy seam around base
    const seamMesh = new THREE.Mesh(new THREE.BoxGeometry(1.13, 0.035, 0.75), glowMat);
    seamMesh.position.y = 0.16;
    crateRoot.add(seamMesh);

    // Animated Front Locking Clasps
    const latchGeo = new THREE.BoxGeometry(0.11, 0.18, 0.06);
    const leftLatch = new THREE.Mesh(latchGeo, glowMat);
    leftLatch.position.set(-0.28, 0.19, 0.38);
    const rightLatch = new THREE.Mesh(latchGeo, glowMat);
    rightLatch.position.set(0.28, 0.19, 0.38);
    crateRoot.add(leftLatch, rightLatch);

    // Hinged Upper Lid (pivots along back top edge z = -0.36, y = 0.20)
    const lidPivot = new THREE.Group();
    lidPivot.position.set(0, 0.20, -0.36);
    crateRoot.add(lidPivot);

    const lidBody = new THREE.Mesh(new THREE.BoxGeometry(1.14, 0.22, 0.76), gunmetalMat);
    lidBody.position.set(0, 0.11, 0.36);
    lidPivot.add(lidBody);

    const lidCrest = new THREE.Mesh(new THREE.BoxGeometry(0.84, 0.07, 0.54), armorTrimMat);
    lidCrest.position.set(0, 0.24, 0.36);
    lidPivot.add(lidCrest);

    const lidStripe = new THREE.Mesh(new THREE.BoxGeometry(0.76, 0.025, 0.08), glowMat);
    lidStripe.position.set(0, 0.275, 0.36);
    lidPivot.add(lidStripe);

    // Volumetric Light Shaft Cone emerging from inside
    const beamGeo = new THREE.CylinderGeometry(0.62, 0.22, 1.55, 24, 1, true);
    const beamMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(accentColorRef.current),
      transparent: true,
      opacity: 0,
      side: THREE.DoubleSide,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    const lightBeam = new THREE.Mesh(beamGeo, beamMat);
    lightBeam.position.set(0, 0.85, 0);
    crateRoot.add(lightBeam);

    // Floating holographic reward core that rises out of open crate
    const coreGeo = new THREE.OctahedronGeometry(0.22, 0);
    const rewardCore = new THREE.Mesh(coreGeo, glowMat);
    rewardCore.position.set(0, 0.05, 0);
    rewardCore.visible = false;
    crateRoot.add(rewardCore);

    // Exploding 3D spark particles
    const SPARK_COUNT = 64;
    const sparkPositions = new Float32Array(SPARK_COUNT * 3);
    const sparkVel: Array<{ vx: number; vy: number; vz: number }> = [];
    for (let i = 0; i < SPARK_COUNT; i++) {
      const ang = Math.random() * Math.PI * 2;
      const spd = 0.7 + Math.random() * 1.4;
      sparkPositions[i * 3] = 0;
      sparkPositions[i * 3 + 1] = 0.2;
      sparkPositions[i * 3 + 2] = 0;
      sparkVel.push({
        vx: Math.cos(ang) * spd * 0.55,
        vy: 1.2 + Math.random() * 1.7,
        vz: Math.sin(ang) * spd * 0.55,
      });
    }
    const sparkGeo = new THREE.BufferGeometry();
    sparkGeo.setAttribute('position', new THREE.BufferAttribute(sparkPositions, 3));
    const sparkMat = new THREE.PointsMaterial({
      color: new THREE.Color(accentColorRef.current),
      size: 0.06,
      transparent: true,
      opacity: 0,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    const sparks = new THREE.Points(sparkGeo, sparkMat);
    crateRoot.add(sparks);

    let sparksBurstStarted = false;
    let raf = 0;
    let lastNow = performance.now();

    const animate = (now: number) => {
      raf = requestAnimationFrame(animate);
      const dt = Math.min(0.05, (now - lastNow) / 1000);
      lastNow = now;
      const elapsedSec = (now - stageChangedAtRef.current) / 1000;

      const c = new THREE.Color(accentColorRef.current);
      glowMat.color.copy(c);
      glowMat.emissive.copy(c);
      beamMat.color.copy(c);
      sparkMat.color.copy(c);
      coreLight.color.copy(c);

      const curStage = stageRef.current;
      if (curStage === 'shaking') {
        sparksBurstStarted = false;
        const intensity = Math.min(1, elapsedSec / 0.85);
        crateRoot.rotation.z = Math.sin(now * 0.048) * 0.09 * (0.4 + intensity);
        crateRoot.rotation.x = Math.cos(now * 0.036) * 0.05 * intensity;
        crateRoot.rotation.y = Math.sin(now * 0.002) * 0.35;
        crateRoot.position.y = Math.abs(Math.sin(now * 0.025)) * 0.07 * intensity;

        // Latches slide outward before lid pops
        const unlatch = Math.max(0, (elapsedSec - 0.5) * 2.0);
        leftLatch.position.x = -0.28 - unlatch * 0.14;
        rightLatch.position.x = 0.28 + unlatch * 0.14;
        lidPivot.rotation.x = -unlatch * 0.14;
        coreLight.intensity = 1.2 + intensity * 3.5;
        beamMat.opacity = unlatch * 0.2;
        rewardCore.visible = false;
        sparkMat.opacity = 0;
      } else if (curStage === 'opened') {
        if (!sparksBurstStarted) {
          sparksBurstStarted = true;
          const posAttr = sparkGeo.getAttribute('position') as THREE.BufferAttribute;
          for (let i = 0; i < SPARK_COUNT; i++) {
            posAttr.setXYZ(i, (Math.random() - 0.5) * 0.4, 0.22, (Math.random() - 0.5) * 0.25);
          }
          posAttr.needsUpdate = true;
        }

        // Spring-hinge lid open 108 deg
        const openT = Math.min(1, elapsedSec / 0.42);
        const overshoot = 1 - Math.pow(1 - openT, 3) * Math.cos(openT * Math.PI * 1.4);
        lidPivot.rotation.x = -1.88 * Math.min(1.06, overshoot);
        leftLatch.position.x = -0.42;
        rightLatch.position.x = 0.42;

        crateRoot.rotation.z = THREE.MathUtils.lerp(crateRoot.rotation.z, 0, 0.2);
        crateRoot.rotation.x = THREE.MathUtils.lerp(crateRoot.rotation.x, 0, 0.2);
        crateRoot.rotation.y += dt * 0.55;
        crateRoot.position.y = THREE.MathUtils.lerp(crateRoot.position.y, 0, 0.2);

        coreLight.intensity = 5.5 + Math.sin(now * 0.008) * 1.1;
        beamMat.opacity = 0.34 + Math.sin(now * 0.006) * 0.06;
        lightBeam.rotation.y += dt * 1.1;

        rewardCore.visible = true;
        const riseT = Math.min(1, elapsedSec / 0.55);
        rewardCore.position.y = 0.15 + riseT * 0.48 + Math.sin(now * 0.004) * 0.05;
        rewardCore.rotation.y += dt * 2.2;
        rewardCore.rotation.x = Math.sin(now * 0.002) * 0.25;

        const sparkFade = Math.max(0, 1 - elapsedSec / 1.45);
        sparkMat.opacity = sparkFade;
        if (sparkFade > 0) {
          const posAttr = sparkGeo.getAttribute('position') as THREE.BufferAttribute;
          for (let i = 0; i < SPARK_COUNT; i++) {
            const v = sparkVel[i];
            const nx = posAttr.getX(i) + v.vx * dt;
            const ny = posAttr.getY(i) + (v.vy - elapsedSec * 1.4) * dt;
            const nz = posAttr.getZ(i) + v.vz * dt;
            posAttr.setXYZ(i, nx, ny, nz);
          }
          posAttr.needsUpdate = true;
        }
      } else {
        crateRoot.rotation.y += dt * 0.45;
        lidPivot.rotation.x = 0;
        leftLatch.position.x = -0.28;
        rightLatch.position.x = 0.28;
        coreLight.intensity = 0.8;
        beamMat.opacity = 0;
        rewardCore.visible = false;
        sparkMat.opacity = 0;
      }

      renderer.render(scene, camera);
    };
    raf = requestAnimationFrame(animate);

    const onResize = () => {
      if (!container) return;
      camera.aspect = container.clientWidth / Math.max(1, container.clientHeight);
      camera.updateProjectionMatrix();
      renderer.setSize(container.clientWidth, container.clientHeight);
    };
    window.addEventListener('resize', onResize);

    return () => {
      cancelAnimationFrame(raf);
      window.removeEventListener('resize', onResize);
      discGeo.dispose();
      discMat.dispose();
      baseMesh.geometry.dispose();
      barGeo.dispose();
      seamMesh.geometry.dispose();
      latchGeo.dispose();
      lidBody.geometry.dispose();
      lidCrest.geometry.dispose();
      lidStripe.geometry.dispose();
      beamGeo.dispose();
      beamMat.dispose();
      coreGeo.dispose();
      sparkGeo.dispose();
      sparkMat.dispose();
      gunmetalMat.dispose();
      armorTrimMat.dispose();
      glowMat.dispose();
      envTarget.dispose();
      pmrem.dispose();
      renderer.dispose();
    };
  }, []);

  return <div ref={hostRef} className="chest-3d-canvas" />;
};
