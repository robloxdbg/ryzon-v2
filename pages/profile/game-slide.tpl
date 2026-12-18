<li class="switcher-item slide-item-container [[RBX:ACTIVE]]" data-index="[[RBX:INDEX]]" ng-class="{'active': switcher.games.currPage == [[RBX:INDEX]]}">
<div class="col-sm-6 slide-item-container-left">
<div class="slide-item-emblem-container">
<a href="/games/[[RBX:PLACEID]]">
<img class="slide-item-image" data-emblem-id="[[RBX:PLACEID]]" data-src="" image-retry="" src="" thumbnail="[[RBX:THUMBJSON]]"/>
</a>
</div>
</div>
<div class="col-sm-6 slide-item-container-right games">
<div class="slide-item-info">
<div class="text-overflow slide-item-name games font-title" ng-non-bindable="">[[RBX:NAME]]</div>
<p class="text-description para-overflow slide-item-description games" ng-non-bindable="">[[RBX:DESCRIPTION]]</p>
</div>
<div class="slide-item-stats">
<ul class="hlist">
<li class="list-item">
<div class="text-label slide-item-stat-title" ng-bind="'Label.Playing' | translate" ng-if="appMeta.isI18nEnabled"></div>
<div class="text-label slide-item-stat-title" ng-if="!appMeta.isI18nEnabled">Playing</div>
<div class="text-lead slide-item-members-count">[[RBX:PLAYING]]</div>
</li>
<li class="list-item">
<div class="text-label slide-item-stat-title" ng-bind="'Label.Visits' | translate" ng-if="appMeta.isI18nEnabled"></div>
<div class="text-label slide-item-stat-title" ng-if="!appMeta.isI18nEnabled">Visits</div>
<div class="text-lead text-overflow slide-item-my-rank games">[[RBX:VISITS]]</div>
</li>
</ul>
</div>
</div>
</li>