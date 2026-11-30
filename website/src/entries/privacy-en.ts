import { createApp } from 'vue';
import '../styles/tokens.css';
import '../styles/privacy-doc.css';
import PrivacyEnView from '../views/PrivacyEnView.vue';

if (!Object.hasOwn(HTMLElement.prototype, 'popover')) {
  import('@oddbird/popover-polyfill');
}

createApp(PrivacyEnView).mount('#app');
