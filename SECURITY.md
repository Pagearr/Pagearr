# Security policy

## Supported versions

The latest stable release receives fixes. Upgrade to it before you report a problem.

## Reporting a vulnerability

Please **do not open a public issue**. Use GitHub's
[private vulnerability reporting](https://github.com/Pagearr/Pagearr/security/advisories/new)
and include steps to reproduce, affected version and impact.

You can expect an acknowledgement within 7 days. Once a fix is released we credit the
reporter unless you prefer to stay anonymous.

## Scope

In scope: authentication and API key handling, path traversal, SSRF via feed or provider URLs,
unsafe archive extraction, injection, secrets in logs or API responses, container hardening.

Out of scope: issues that require an already compromised host or admin account, and
vulnerabilities in third-party services Pagearr talks to.
