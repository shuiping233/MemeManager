import * as path from 'node:path';
import { defineConfig } from 'rspress/config';
import { buildChangelog } from './scripts/build-changelog';

// 在 Rspress 扫描路由前，把逐版本源文件聚合成单个 changelog 页面
buildChangelog();

export default defineConfig({
  root: path.join(__dirname, 'docs'),
  outDir: path.join(__dirname, 'dist'),
  icon: '/icon.png',
  globalStyles: path.join(__dirname, 'styles/index.css'),
  title: 'MemeManager',
  description: '基于 .NET 10 与 WinUI 3 的高效本地表情包管理工具',
  lang: 'zh',
  locales: [
    {
      lang: 'zh',
      label: '简体中文',
      title: 'MemeManager',
      description: '基于 .NET 10 与 WinUI 3 的高效本地表情包管理工具',
    },
    {
      lang: 'en',
      label: 'English',
      title: 'MemeManager',
      description: 'An efficient local meme manager built with .NET 10 and WinUI 3',
    },
  ],
  themeConfig: {
    lastUpdated: true,
    socialLinks: [
      {
        icon: 'github',
        mode: 'link',
        content: 'https://github.com/shuiping233/MemeManager',
      },
    ],
    locales: [
      {
        lang: 'zh',
        label: '简体中文',
        outlineTitle: '本页目录',
        prevPageText: '上一页',
        nextPageText: '下一页',
        searchPlaceholderText: '搜索文档',
        nav: [
          {
            text: '使用指南',
            link: '/guide/getting-started',
            activeMatch: '/guide/',
          },
          {
            text: '更新记录',
            link: '/changelog',
            activeMatch: '^/changelog',
          },
          {
            text: 'GitHub Releases',
            link: 'https://github.com/shuiping233/MemeManager/releases/latest',
          },
          {
            text: 'CNB Releases',
            link: 'https://cnb.cool/shuiping233/MemeManager/-/releases',
          },
        ],
        sidebar: {
          '/guide/': [
            {
              text: '开始使用',
              items: [
                {
                  text: '快速上手',
                  link: '/guide/getting-started',
                },
                {
                  text: '主界面与基础操作',
                  link: '/guide/basics',
                },
              ],
            },
            {
              text: '功能详解',
              items: [
                {
                  text: '编辑模式与批量操作',
                  link: '/guide/edit-mode',
                },
                {
                  text: 'OCR 自动命名',
                  link: '/guide/ocr',
                },
                {
                  text: 'Mini 模式',
                  link: '/guide/mini-mode',
                },
                {
                  text: '快捷键',
                  link: '/guide/shortcuts',
                },
              ],
            },
            {
              text: '配置与数据',
              items: [
                {
                  text: '设置',
                  link: '/guide/settings',
                },
                {
                  text: '数据目录与备份',
                  link: '/guide/data',
                },
                {
                  text: '常见问题',
                  link: '/guide/faq',
                },
              ],
            },
            {
              text: '开发',
              items: [
                {
                  text: '从源码构建',
                  link: '/guide/build',
                },
              ],
            },
          ],
        },
      },
      {
        lang: 'en',
        label: 'English',
        outlineTitle: 'On this page',
        prevPageText: 'Previous',
        nextPageText: 'Next',
        searchPlaceholderText: 'Search docs',
        nav: [
          {
            text: 'Guide',
            link: '/en/guide/getting-started',
            activeMatch: '/en/guide/',
          },
          {
            text: 'Changelog',
            link: '/en/changelog',
            activeMatch: '^/en/changelog',
          },
          {
            text: 'GitHub Releases',
            link: 'https://github.com/shuiping233/MemeManager/releases/latest',
          },
          {
            text: 'CNB Releases',
            link: 'https://cnb.cool/shuiping233/MemeManager/-/releases',
          },
        ],
        sidebar: {
          '/en/guide/': [
            {
              text: 'Getting Started',
              items: [
                {
                  text: 'Quick Start',
                  link: '/en/guide/getting-started',
                },
                {
                  text: 'Main Window & Basics',
                  link: '/en/guide/basics',
                },
              ],
            },
            {
              text: 'Features',
              items: [
                {
                  text: 'Edit Mode & Batch Actions',
                  link: '/en/guide/edit-mode',
                },
                {
                  text: 'OCR Naming',
                  link: '/en/guide/ocr',
                },
                {
                  text: 'Mini Mode',
                  link: '/en/guide/mini-mode',
                },
                {
                  text: 'Keyboard Shortcuts',
                  link: '/en/guide/shortcuts',
                },
              ],
            },
            {
              text: 'Settings & Data',
              items: [
                {
                  text: 'Settings',
                  link: '/en/guide/settings',
                },
                {
                  text: 'Data & Backup',
                  link: '/en/guide/data',
                },
                {
                  text: 'FAQ',
                  link: '/en/guide/faq',
                },
              ],
            },
            {
              text: 'Development',
              items: [
                {
                  text: 'Build from Source',
                  link: '/en/guide/build',
                },
              ],
            },
          ],
        },
      },
    ],
  },
});
