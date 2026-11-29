<script setup lang="ts">
import GithubRelease from "../controls/GithubRelease.vue";
import CodeBlock from "../controls/CodeBlock.vue";
import { t } from "../../i18n";
</script>

<template>
  <div>
    <div class="header">
      <h1>{{ t('download.title') }}</h1>
    </div>
    <p v-html="t('download.speedTip')"></p>

    <div class="header">
      <h1>{{ t('download.stableTitle') }}</h1>
      <p>{{ t('download.stableDesc') }}</p>
    </div>
    <h2>{{ t('download.officialSource') }}</h2>
    <GithubRelease></GithubRelease>

    <h2>{{ t('download.aurSource') }}</h2>
    <CodeBlock code="paru -S bedrockboot" />

    <div class="header">
      <h1>{{ t('download.previewTitle') }}</h1>
      <p>{{ t('download.previewDesc') }}</p>
    </div>
    <h2>{{ t('download.officialSource') }}</h2>
    <GithubRelease :prerelease="true"></GithubRelease>
  </div>
</template>

<style scoped>

h2 {
  margin-top: 32px;
  margin-bottom: 12px;
  font-size: 20px;
  font-weight: 600;
}
</style>