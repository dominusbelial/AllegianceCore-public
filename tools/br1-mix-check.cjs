// br1-mix-check.cjs FILE: the page's mixer (wwwroot/sound-mixer.js) against the desktop's. FILE comes from
// BR1_MIX_OUT=FILE dotnet test tests/Allegiance.ClientCore.MonoGame.Tests --filter BR1PageMixTests
const fs = require('fs'), path = require('path');
(async () => {
  const code = fs.readFileSync(path.join(__dirname, '../src/Allegiance.ClientCore.Web/wwwroot/sound-mixer.js'));
  const { Mixer } = await import('data:text/javascript;base64,' + code.toString('base64'));
  const { rate, block, frames, waves, mixed } = JSON.parse(fs.readFileSync(process.argv[2]));
  const mixer = new Mixer(rate), out = new Float32Array(block * 2);
  for (const w of waves) { const bytes = new Uint8Array(Buffer.from(w.data, 'base64')); mixer.addWave(w.id, new Int16Array(bytes.buffer), w.rate, w.channels); }
  let worst = 0, at = 0, power = 0, error = 0;
  frames.forEach((state, n) => {
    mixer.tell(Float64Array.from(state)); mixer.render(out);
    out.forEach((v, i) => { const want = mixed[n * out.length + i], off = Math.abs(v - want); power += want * want; error += off * off; if (off > worst) { worst = off; at = n; } });
  });
  console.log(`${frames.length} blocks, largest difference ${worst.toExponential(2)} (block ${at}), error ${(10 * Math.log10(error / power)).toFixed(1)} dB below the sound`);
  process.exit(worst < 0.001 ? 0 : 1);
})();
