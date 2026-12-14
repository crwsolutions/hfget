# hfget

Download Hugging Face models (GGUF and Basalt formats) with parallel, resumable downloads.

![Download command output](art/download.png)

## Features

- **Parallel downloads** - Download multiple files simultaneously with configurable thread count
- **Resumable downloads** - Automatically resume interrupted downloads
- **GGUF support** - Specifically designed for llama.cpp GGUF models, including multi-file split models
- **Basalt support** - Downloads self-contained `.basalt` packs and prints the matching `basalt serve` command
- **Smart file detection** - Automatically finds matching model shards and mmproj files
- **Interactive selection** - Asks which model file to download when several match, or pick any files with `-s, --select`
- **Progress tracking** - Real-time progress bars for all downloads
- **Llama.cpp integration** - Outputs ready-to-run llama-server command

## Installation

Download the latest release from the [GitHub releases page](https://github.com/crwsolutions/hfget/releases) or build from source:

```bash
dotnet build
```

### CLI Tool Installation

Build the project and pack the package:

```powershell
dotnet build src/HfGet/HfGet.csproj -c Release
dotnet pack src/HfGet/HfGet.csproj -c Release --no-build
```

Install the tool globally:

```powershell
dotnet tool install --global --add-source .\src\HfGet\bin\Release crwsolutions.hfget
```

After installation, `hfget` is directly available in your terminal (defined by `<ToolCommandName>` in the csproj).

### Update

After a new `dotnet pack` with a higher version (update `<Version>` in csproj):

```powershell
dotnet tool update --global --add-source .\src\HfGet\bin\Release crwsolutions.hfget
```

## Usage

### Download a model

#### With Default command

```bash
hfget <model> [targetDir]
```

#### Or with explicit command

```bash
hfget download <model> [targetDir]
```

**Aliases:** `get`

**Arguments:**
- `<model>` - Model identifier in format `author/model:variant`
- `[targetDir]` - Destination directory (default: current directory)

**Options:**
- `--token <token>` - Hugging Face API token (for private models)
- `--threads <count>` - Number of parallel download threads (default: 4)
- `-f, --folder` - Create a folder with the model name
- `-s, --select` - Interactively select which files to download (the variant is ignored)
- `-w, --overwrite` - Overwrite existing files without prompting

### List model files

```bash
hfget list <model>
```

**Arguments:**
- `<model>` - Model identifier in format `author/model`

**Options:**
- `--token <token>` - Hugging Face API token (for private models)

![List command output](art/list.png)

## Examples

### Download a model to current directory (default)

```bash
hfget download bartowski/Llama-3.2-1B-Instruct-GGUF:q4_k_m
```

This will:
1. Search for a model file (`.gguf` or `.basalt`) containing `q4_k_m` in the filename
2. If the model is split (for example `model-00001-of-00003.gguf`), download every shard in the set
3. Look for an associated `mmproj` file (for vision models)
4. Download matching files directly to the current directory (or into a model folder when `-f` is used)
5. Print a command to run with `llama-server.exe`, using the first shard as the model path

Split GGUF shards must stay together with their original filenames. Do not concatenate them: llama.cpp loads the remaining shards when `-m` points to the `-00001-of-...gguf` file.

If the `:variant` part is left out and the repository holds several model files, hfget asks which one to download.

### Download a model to a specific directory

```bash
hfget download bartowski/Llama-3.2-1B-Instruct-GGUF:q4_k_m ./models
```

### Download with custom thread count

```bash
hfget get "mistralai/Mistral-7B-Instruct-v0.3:q4_k_m" --threads 8 ./models
```

### Download a Basalt model

```bash
hfget download ukisai/Swift-Qwen4-35B-A3B-Basalt:nvfp4 ./models
```

This downloads `Swift-Qwen4-35B-A3B-NVFP4.basalt` and prints:

```
Run command:
basalt serve ".\models\Swift-Qwen4-35B-A3B-NVFP4.basalt" --kv int8 --ple-io ram
```

A Basalt pack is self-contained: it bundles the weights, tokenizer, chat protocol, vision tower and drafters in a single file, so there is no separate `mmproj` download. See the [Basalt project](https://basalt.jgulfo.com/) for details.

### Select files interactively

```bash
hfget download -s unsloth/Qwen3.5-2B-GGUF
```

A picker lists every file in the repository with its size: toggle files with `space` and confirm with `enter`. Use it to download exactly the files you want - the `:variant` part of the model identifier is ignored.

### Download a private model

```bash
hfget download --token hf_XXXXXXXXXX private-user/private-model:q5_k_m
```

### Download with folder organization

```bash
hfget download -f unsloth/Qwen3.5-2B-GGUF:IQ2_XXS ./models
```

This will:
1. Search for a `.gguf` file containing `IQ2_XXS` in the filename
2. Look for an associated `mmproj` file (for vision models)
3. Create a folder `models/unsloth_Qwen3.5-2B-GGUF_IQ2_XXS`
4. Download files with their original names inside the folder
5. Print a command to run with `llama-server.exe`

### List available files in a model

```bash
hfget list bartowski/Llama-3.2-1B-Instruct-GGUF
```

Output shows all files with their types (GGUF, basalt, mmproj, other) and sizes.

After downloading, hfget displays a ready-to-run command:

```
Run command:
.\llama-server.exe -m "./models/model.gguf" -mm "./models/mmproj.gguf"
```

## How It Works

1. **Parse model identifier** - Extracts repository name and variant from input
2. **Fetch file list** - Queries Hugging Face API for repository files
3. **Find matching files** - Searches for model files (`.gguf` or `.basalt`) containing the variant, plus `mmproj` files for GGUF models
4. **Download files** - Downloads files in parallel with progress tracking
5. **Generate command** - Outputs a ready-to-run server command: `llama-server` for GGUF models, `basalt serve` for Basalt packs

## License

MIT License - see [LICENSE](LICENSE) file for details.