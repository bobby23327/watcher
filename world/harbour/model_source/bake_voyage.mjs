import {save} from './mesh.mjs';
import {surveyLaunch} from './survey_launch.mjs';
import {timberLanding} from './timber_landing.mjs';

const models = new URL('../models/',import.meta.url);
save(surveyLaunch(), models);
for (const site of ['station','kittiwake']) save(timberLanding(site), models);
