import {save} from './mesh.mjs';
import {surveyLaunch} from './survey_launch.mjs';
import {bakeLaunchCollision} from './survey_collision.mjs';
import {bakeSurveyWaterline} from './survey_waterline.mjs';
import {bakeBearingReceiver} from './bake_bearing_receiver.mjs';
import {bakeHelmLever} from './bake_helm_lever.mjs';
import {timberLanding} from './timber_landing.mjs';

const models = new URL('../models/',import.meta.url);
save(surveyLaunch(), models);
bakeLaunchCollision();
bakeSurveyWaterline();
bakeBearingReceiver();
bakeHelmLever();
for (const site of ['station','kittiwake']) save(timberLanding(site), models);
