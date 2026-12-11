// SPIKE (engine-architecture/19) - throwaway. Worker placement of the game half.
import { start } from './game-host.js';

self.addEventListener('message', function once(e) {
  if (e.data?.type !== 'init') return;
  self.removeEventListener('message', once);
  start(e.data.canvas, self, e.data);
});
