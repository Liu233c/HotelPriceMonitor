import { createApp } from 'vue';
import '../styles/tokens.css';
import '../styles/privacy-doc.css';
import PrivacyZhView from '../views/PrivacyZhView.vue';

if (!Object.hasOwn(HTMLElement.prototype, 'popover')) {
  import('@oddbird/popover-polyfill');
}

createApp(PrivacyZhView).mount('#app');
