// Web Awesome components that the pages use, and the texts that they say themselves.
import '@awesome.me/webawesome/dist/components/button/button.js';
import '@awesome.me/webawesome/dist/components/callout/callout.js';
import '@awesome.me/webawesome/dist/components/checkbox/checkbox.js';
import '@awesome.me/webawesome/dist/components/dialog/dialog.js';
import '@awesome.me/webawesome/dist/components/dropdown/dropdown.js';
import '@awesome.me/webawesome/dist/components/dropdown-item/dropdown-item.js';
import '@awesome.me/webawesome/dist/components/input/input.js';
import '@awesome.me/webawesome/dist/components/progress-bar/progress-bar.js';
import '@awesome.me/webawesome/dist/components/radio-group/radio-group.js';
import '@awesome.me/webawesome/dist/components/radio/radio.js';
import '@awesome.me/webawesome/dist/components/textarea/textarea.js';
import { registerTranslation } from '@awesome.me/webawesome/dist/utilities/localize.js';
import en from '@awesome.me/webawesome/dist/translations/en.js';

registerTranslation({ ...en, $code: 'sk', $name: 'Slovenčina', close: 'Zavrieť', loading: 'Načítava sa', progress: 'Priebeh' });
