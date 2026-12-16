# Community franchise templates

This branch holds the community collection for the Franchise Organizer plugin. Servers read it from
`raw.githubusercontent.com` when an administrator opens **Templates → Browse community templates**.

**Do not edit it by hand.** The [community templates workflow](../main/.github/workflows/community-templates.yml)
writes every file here:

| File | What it is |
| --- | --- |
| `index.json` | The list the plugin shows: name, description, size, checksum, votes, rating and latest reviews of each template. |
| `templates/<slug>.json` | An approved template, exactly as the plugin downloads it. Its SHA-256 is in the index. |
| `submissions.json` | Which issue each template came from, who submitted and who approved it. |

## How a template gets here

1. Someone submits it with the **Submit a franchise template** issue form (or **Share → Submit** in the plugin).
2. The workflow checks it with the same rules as the plugin and comments with the result.
3. A maintainer adds the `approved` label. The workflow copies the template here and rebuilds the index.
4. People vote with 👍 / 👎 on the issue and review it in comments, with `/rate 1` to `/rate 5`.
   The index picks up votes and reviews every night.
5. A maintainer adds the `removed` label to take a template out again.

See [docs/templates.md](../main/docs/templates.md) for the format and the full process.
