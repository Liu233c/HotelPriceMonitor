import { createApp } from 'vue';
import '../styles/tokens.css';
import HomeView from '../views/HomeView.vue';

if (!Object.hasOwn(HTMLElement.prototype, 'popover')) {
  import('@oddbird/popover-polyfill');
}

createApp(HomeView).mount('#app');
