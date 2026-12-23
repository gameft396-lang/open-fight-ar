import * as THREE from 'three';
import { getBrushedMetalBump, getCarbonWeaveTexture } from './pbrTextures';

export function buildDroneMesh(colorHex: string, radius: number, isBoss: boolean): THREE.Group {
  const group = new THREE.Group();
  const color = new THREE.Color(colorHex);

  const titaniumMat = new THREE.MeshStandardMaterial({
    color: 0x1a202c,
    metalness: 0.88,
    roughness: 0.28,
    bumpMap: getBrushedMetalBump(),
    bumpScale: 0.004,
    envMapIntensity: 1.5,
  });

  const carbonMat = new THREE.MeshStandardMaterial({
    color: 0x11151d,
    map: getCarbonWeaveTexture(),
    metalness: 0.45,
    roughness: 0.45,
  });

  const opticMat = new THREE.MeshStandardMaterial({
    color,
    emissive: color,
    emissiveIntensity: isBoss ? 2.6 : 1.9,
    metalness: 0.1,
    roughness: 0.1,
  });

  // Generous invisible hitbox sphere so shooting drones feels crisp and responsive
  const hitbox = new THREE.Mesh(
    new THREE.SphereGeometry(Math.max(0.68, radius * 1.9), 12, 12),
    new THREE.MeshBasicMaterial({ transparent: true, opacity: 0.0, depthWrite: false })
  );
  group.add(hitbox);

  // Central armored fuselage
  const chassis = new THREE.Mesh(
    new THREE.CylinderGeometry(radius * 0.48, radius * 0.36, radius * 0.38, 12),
    titaniumMat
  );
  chassis.castShadow = true;
  group.add(chassis);

  // Gimbal optic sensor sphere
  const optic = new THREE.Mesh(new THREE.SphereGeometry(radius * 0.22, 18, 18), opticMat);
  optic.position.set(0, -radius * 0.05, radius * 0.36);
  group.add(optic);

  // 4 carbon quad-rotor arms + turbine shrouds
  const armAngles = [Math.PI / 4, (3 * Math.PI) / 4, (-3 * Math.PI) / 4, -Math.PI / 4];
  armAngles.forEach((a) => {
    const ax = Math.cos(a) * radius * 0.82;
    const az = Math.sin(a) * radius * 0.82;

    const arm = new THREE.Mesh(
      new THREE.CylinderGeometry(radius * 0.045, radius * 0.055, radius * 0.88, 8),
      carbonMat
    );
    arm.rotation.z = Math.PI / 2;
    arm.rotation.y = -a;
    arm.position.set(ax * 0.52, radius * 0.06, az * 0.52);
    group.add(arm);

    const shroud = new THREE.Mesh(
      new THREE.TorusGeometry(radius * 0.28, radius * 0.04, 10, 22),
      titaniumMat
    );
    shroud.rotation.x = Math.PI / 2;
    shroud.position.set(ax, radius * 0.08, az);
    group.add(shroud);

    const navLed = new THREE.Mesh(new THREE.SphereGeometry(radius * 0.055, 10, 10), opticMat);
    navLed.position.set(ax, radius * 0.02, az);
    group.add(navLed);
  });

  // Orbital gyro / boss halo ring
  const ring = new THREE.Mesh(
    new THREE.TorusGeometry(radius * 1.12, radius * 0.032, 8, 32),
    opticMat
  );
  ring.rotation.x = Math.PI / 2.2;
  ring.name = 'gyro_ring';
  group.add(ring);

  if (isBoss) {
    const outerHalo = new THREE.Mesh(
      new THREE.TorusGeometry(radius * 1.45, radius * 0.04, 8, 40),
      opticMat
    );
    outerHalo.rotation.y = Math.PI / 4;
    outerHalo.name = 'boss_halo';
    group.add(outerHalo);
  }

  return group;
}
